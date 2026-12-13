namespace Offside.Core.Settings;

public static class EnumCycle
{
    /// <summary>O valor seguinte da enumeração; depois do último volta ao primeiro.</summary>
    public static T Next<T>(this T value) where T : struct, Enum
    {
        var values = Enum.GetValues<T>();
        var index = Array.IndexOf(values, value);
        return values[(index + 1) % values.Length];
    }
}
