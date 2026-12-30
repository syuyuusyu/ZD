// Selecting a theme only changes the rendering of an existing layout.
internal abstract class MapTheme
{
    internal static MapTheme Default { get; } = new WastelandTheme();
    internal static MapTheme City { get; } = new CityTheme();
    internal static MapTheme LastLights { get; } = new LastLightsTheme();

    internal MapTheme Next() => this == City ? LastLights : this == LastLights ? Default : City;

    internal abstract string Title { get; }
    internal abstract string ViewLabels { get; }
    internal abstract TerrainLayer Build(MapLayout layout, MapProjection projection);
}
