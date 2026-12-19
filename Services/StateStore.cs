using System.IO;
using System.Text.Json;
using NWSLauncher.Models;

namespace NWSLauncher.Services;

public sealed class StateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;

    public StateStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, "state.json");
    }

    public string FilePath => _filePath;

    public LauncherState Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var state = JsonSerializer.Deserialize<LauncherState>(File.ReadAllText(_filePath), JsonOptions);
                if (state != null)
                {
                    return state;
                }
            }
        }
        catch
        {
            // A damaged state file must not prevent the launcher from starting.
        }
        return new LauncherState();
    }

    public void Save(LauncherState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch
        {
            // Non-fatal: the launcher still works, settings just won't persist.
        }
    }
}
