using System.IO;
using System.Text.Json;
using EvalLedger.wpf.ViewModels;

namespace EvalLedger.wpf.Client;

internal sealed class Preferences
{
    public bool Dark
    {
        get; set;
    }
    public bool? Collapsed
    {
        get; set;
    }
    public double RailWidth { get; set; } = 176;
    public string Project { get; set; } = "api";
    public Dictionary<string, double> Dividers { get; set; } = [];
    public Dictionary<string, TileBox[]> Boards { get; set; } = [];
    private string file = "";
    public static Preferences Load(string folder)
    {
        var path = Path.Combine(folder, "appearance.json");
        Preferences result = new();
        try
        {
            if (File.Exists(path))
                result = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        result.file = path;
        return result;
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        Kernel.Net.AtomicFile.MoveReplacing(temp, file);
    }
}
