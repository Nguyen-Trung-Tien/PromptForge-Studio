# Example: WinUI 3 Semantic Page Structure (No Root ScrollViewer)

```xml
<Grid Background="{ThemeResource AppCanvasBrush}">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="35*" MinWidth="320" />
        <ColumnDefinition Width="Auto" />
        <ColumnDefinition Width="65*" MinWidth="480" />
    </Grid.ColumnDefinitions>

    <Border Grid.Column="0" Background="{ThemeResource AppSurface1Brush}" BorderBrush="{ThemeResource AppBorderBrush}" BorderThickness="0,0,1,0">
        <!-- Single internal vertical ScrollViewer only -->
    </Border>
</Grid>
```
