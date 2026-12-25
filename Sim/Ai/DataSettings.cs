using System.Collections.Concurrent;
using System.Reflection;

namespace Sim.Ai;

/// <summary>
/// The settings of a behaviour, of senses, of a body, as a file names them: its public init properties of simple types (numbers, true or false,
/// texts, gaits, cells), in lower case at the beginning. So whatever has settings can be written as data, a game's own behaviours as well.
/// Angles are degrees in a file ("fovDegrees" for <c>FovRadians</c>), and a <c>Facing</c> is a direction as in a level.
/// </summary>
internal sealed class DataSetting
{
    internal enum Form { Whole, Number, Flag, Text, Gait, Cell, Degrees, Direction }

    private DataSetting(string key, PropertyInfo property, Form kind) => (Key, Property, Kind) = (key, property, kind);

    public string Key { get; }
    public PropertyInfo Property { get; }
    public Form Kind { get; }

    private static readonly ConcurrentDictionary<Type, DataSetting[]> Known = new();

    /// <summary>In order of their keys, whatever order the runtime lists properties in.</summary>
    public static IReadOnlyList<DataSetting> Of(Type type) => Known.GetOrAdd(type, static t =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetMethod is { IsPublic: true } && p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0)
            .Select(Make).OfType<DataSetting>().OrderBy(s => s.Key, StringComparer.Ordinal).ToArray());

    private static DataSetting? Make(PropertyInfo p)
    {
        const string radians = "Radians";
        var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        Form? form = type == typeof(int) ? Form.Whole
            : type == typeof(double) ? p.Name.EndsWith("Facing", StringComparison.Ordinal) ? Form.Direction : p.Name.EndsWith(radians, StringComparison.Ordinal) ? Form.Degrees : Form.Number
            : type == typeof(bool) ? Form.Flag : type == typeof(string) ? Form.Text : type == typeof(Gait) ? Form.Gait : type == typeof(Int3) ? Form.Cell : null;
        if (form is not { } f) return null;
        string name = f == Form.Degrees ? p.Name[..^radians.Length] + "Degrees" : p.Name;
        return new DataSetting(char.ToLowerInvariant(name[0]) + name[1..], p, f);
    }

    public object? Get(object of) => Property.GetValue(of);
    public void Set(object of, object? value) => Property.SetValue(of, value);
}
