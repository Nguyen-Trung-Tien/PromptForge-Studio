(function () {
  'use strict';

  const root = document.getElementById('root');

  function escapeHtml(str) {
    return String(str || '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;');
  }

  function formatInline(raw) {
    let html = escapeHtml(raw);
    html = html.replace(/`([^`]+)`/g, '<code class="pf-inline-code">$1</code>');
    html = html.replace(/\{\{([a-zA-Z0-9_]+)\}\}/g, '<span class="pf-var-token">{{$1}}</span>');
    html = html.replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
    html = html.replace(/(^|[^*])\*([^*]+)\*/g, '$1<em>$2</em>');
    return html;
  }

  function highlightCodeLine(raw) {
    const trimmed = raw.trim();
    if (trimmed.startsWith('//') || trimmed.startsWith('#') || trimmed.startsWith('--')) {
      return '<span class="pf-cmt">' + escapeHtml(raw) + '</span>';
    }

    let html = escapeHtml(raw);
    html = html.replace(/(&quot;[^&]*?&quot;|'[^']*?')/g, '<span class="pf-str">$1</span>');
    html = html.replace(/\b(const|let|var|function|return|if|else|for|while|async|await|public|private|sealed|class|record|interface|using|namespace|import|from|export|SELECT|FROM|WHERE|INSERT|INTO|UPDATE|DELETE|CREATE|TABLE|VALUES|true|false|null)\b/g, '<span class="pf-kw">$1</span>');
    html = html.replace(/\b(\d+(?:\.\d+)?)\b/g, '<span class="pf-num">$1</span>');
    return html;
  }

  function renderMarkdown(markdown) {
    const lines = String(markdown || '').replace(/\r\n/g, '\n').split('\n');
    let inFence = false;
    let inFrontmatter = lines.length > 0 && lines[0].trim() === '---';
    const parts = [];

    for (let i = 0; i < lines.length; i++) {
      const lineNo = i + 1;
      const line = lines[i];
      const trimmed = line.trim();
      let contentHtml = '';
      let extraClass = '';

      if (i === 0 && inFrontmatter) {
        contentHtml = '<span class="pf-yaml-delim">---</span>';
      } else if (inFrontmatter) {
        if (trimmed === '---') {
          inFrontmatter = false;
          contentHtml = '<span class="pf-yaml-delim">---</span>';
        } else {
          const colon = line.indexOf(':');
          if (colon > 0) {
            contentHtml = '<span class="pf-yaml-key">' + escapeHtml(line.slice(0, colon + 1)) + '</span><span class="pf-yaml-val">' + escapeHtml(line.slice(colon + 1)) + '</span>';
          } else {
            contentHtml = '<span class="pf-yaml-val">' + escapeHtml(line) + '</span>';
          }
        }
      } else if (trimmed.startsWith('```')) {
        inFence = !inFence;
        extraClass = 'pf-code-line';
        contentHtml = '<span class="pf-cmt">' + escapeHtml(line) + '</span>';
      } else if (inFence) {
        extraClass = 'pf-code-line';
        contentHtml = highlightCodeLine(line);
      } else if (line.startsWith('### ')) {
        contentHtml = '<div class="pf-h3">' + formatInline(line.slice(4)) + '</div>';
      } else if (line.startsWith('## ')) {
        contentHtml = '<div class="pf-h2">' + formatInline(line.slice(3)) + '</div>';
      } else if (line.startsWith('# ')) {
        contentHtml = '<div class="pf-h1">' + formatInline(line.slice(2)) + '</div>';
      } else if (trimmed.startsWith('> ')) {
        contentHtml = '<div class="pf-quote">' + formatInline(trimmed.slice(2)) + '</div>';
      } else if (/^[-*]\s+\[x\]\s+/i.test(trimmed)) {
        contentHtml = '<span class="pf-check-done">[x]</span>' + formatInline(trimmed.replace(/^[-*]\s+\[x\]\s+/i, ''));
      } else if (/^[-*]\s+\[\s\]\s+/.test(trimmed)) {
        contentHtml = '<span class="pf-check-todo">[ ]</span>' + formatInline(trimmed.replace(/^[-*]\s+\[\s\]\s+/, ''));
      } else if (/^[-*]\s+/.test(trimmed)) {
        contentHtml = '<span class="pf-bullet">•</span>' + formatInline(trimmed.replace(/^[-*]\s+/, ''));
      } else if (/^\d+\.\s+/.test(trimmed)) {
        const m = trimmed.match(/^(\d+\.)\s+(.*)$/);
        contentHtml = '<span class="pf-bullet">' + escapeHtml(m[1]) + '</span> ' + formatInline(m[2]);
      } else if (trimmed.length === 0) {
        contentHtml = '&nbsp;';
      } else {
        contentHtml = formatInline(line);
      }

      parts.push(
        '<div class="pf-md-line ' + extraClass + '" data-line="' + lineNo + '">' +
        '<span class="pf-ln">' + lineNo + '</span>' +
        '<div class="pf-content">' + contentHtml + '</div>' +
        '</div>'
      );
    }

    root.innerHTML = parts.join('');
  }

  function computeLcsDiff(oldLines, newLines) {
    const m = oldLines.length;
    const n = newLines.length;
    // Fallback to line-by-line for extremely large files to keep UI instant
    if (m * n > 400000) {
      const ops = [];
      const maxLen = Math.max(m, n);
      for (let i = 0; i < maxLen; i++) {
        const o = i < m ? oldLines[i] : null;
        const nv = i < n ? newLines[i] : null;
        if (o === nv) {
          ops.push({ type: 'ctx', lineNo: i + 1, text: nv });
        } else {
          if (o !== null) ops.push({ type: 'del', lineNo: i + 1, text: o });
          if (nv !== null) ops.push({ type: 'add', lineNo: i + 1, text: nv });
        }
      }
      return ops;
    }

    const dp = new Array(m + 1);
    for (let i = 0; i <= m; i++) {
      dp[i] = new Int32Array(n + 1);
    }

    for (let i = m - 1; i >= 0; i--) {
      for (let j = n - 1; j >= 0; j--) {
        dp[i][j] = oldLines[i] === newLines[j]
          ? dp[i + 1][j + 1] + 1
          : (dp[i + 1][j] >= dp[i][j + 1] ? dp[i + 1][j] : dp[i][j + 1]);
      }
    }

    const ops = [];
    let i = 0, j = 0;
    while (i < m && j < n) {
      if (oldLines[i] === newLines[j]) {
        ops.push({ type: 'ctx', lineNo: j + 1, text: newLines[j] });
        i++; j++;
      } else if (dp[i + 1][j] >= dp[i][j + 1]) {
        ops.push({ type: 'del', lineNo: i + 1, text: oldLines[i] });
        i++;
      } else {
        ops.push({ type: 'add', lineNo: j + 1, text: newLines[j] });
        j++;
      }
    }
    while (i < m) {
      ops.push({ type: 'del', lineNo: i + 1, text: oldLines[i] });
      i++;
    }
    while (j < n) {
      ops.push({ type: 'add', lineNo: j + 1, text: newLines[j] });
      j++;
    }
    return ops;
  }

  function renderUnifiedDiff(title, oldText, newText) {
    const oldLines = String(oldText || '').replace(/\r\n/g, '\n').split('\n');
    const newLines = String(newText || '').replace(/\r\n/g, '\n').split('\n');
    const ops = computeLcsDiff(oldLines, newLines);
    const rows = [];

    for (let k = 0; k < ops.length; k++) {
      const op = ops[k];
      if (op.type === 'ctx') {
        rows.push('<tr class="pf-diff-ctx"><td class="pf-diff-ln">' + op.lineNo + '</td><td>  ' + escapeHtml(op.text) + '</td></tr>');
      } else if (op.type === 'del') {
        rows.push('<tr class="pf-diff-del"><td class="pf-diff-ln">' + op.lineNo + '</td><td>- ' + escapeHtml(op.text) + '</td></tr>');
      } else {
        rows.push('<tr class="pf-diff-add"><td class="pf-diff-ln">' + op.lineNo + '</td><td>+ ' + escapeHtml(op.text) + '</td></tr>');
      }
    }

    root.innerHTML =
      '<div class="pf-diff-header"><span>' + escapeHtml(title || 'Diff') + '</span></div>' +
      '<table class="pf-diff-table"><tbody>' + rows.join('') + '</tbody></table>';
  }

  function renderThreeWay(baseTitle, baseText, incomingTitle, incomingText, overrideTitle, overrideText) {
    root.innerHTML =
      '<div class="pf-three-way-grid">' +
      '<section class="pf-pane"><div class="pf-pane-title">' + escapeHtml(baseTitle || 'Base Old') + '</div><pre>' + escapeHtml(baseText || '') + '</pre></section>' +
      '<section class="pf-pane"><div class="pf-pane-title">' + escapeHtml(incomingTitle || 'Incoming New') + '</div><pre>' + escapeHtml(incomingText || '') + '</pre></section>' +
      '<section class="pf-pane"><div class="pf-pane-title">' + escapeHtml(overrideTitle || 'User Override') + '</div><pre>' + escapeHtml(overrideText || '') + '</pre></section>' +
      '</div>';
  }

  function jumpToLine(lineNo) {
    const prev = root.querySelector('.pf-jump-highlight');
    if (prev) prev.classList.remove('pf-jump-highlight');
    const target = root.querySelector('[data-line="' + lineNo + '"]');
    if (target) {
      target.classList.add('pf-jump-highlight');
      target.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
  }

  function handleMessage(msg) {
    if (!msg || typeof msg !== 'object') return;
    switch (msg.type) {
      case 'SET_THEME': {
        const t = msg.theme === 'light' ? 'light' : (msg.theme === 'high-contrast' ? 'high-contrast' : 'dark');
        document.documentElement.setAttribute('data-theme', t);
        break;
      }
      case 'RENDER_MARKDOWN':
        renderMarkdown(msg.markdown);
        break;
      case 'RENDER_DIFF':
        renderUnifiedDiff(msg.title, msg.oldText, msg.newText);
        break;
      case 'RENDER_THREE_WAY':
        renderThreeWay(msg.baseTitle, msg.baseText, msg.incomingTitle, msg.incomingText, msg.overrideTitle, msg.overrideText);
        break;
      case 'JUMP_TO_LINE':
        jumpToLine(msg.lineNumber);
        break;
    }
  }

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', function (ev) {
      handleMessage(ev.data);
    });
    window.chrome.webview.postMessage({ type: 'VIEWER_READY' });
  }
})();
