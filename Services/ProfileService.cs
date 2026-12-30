using System.Text.Json;
using DarkClean.Models;

namespace DarkClean.Services;

/// <summary>Stores the About me page locally, next to the app's other settings.</summary>
public sealed class ProfileService
{
    public string ProfilePath => _path;

    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkClean", "profile.json");

    public UserProfile Load()
    {
        try
        {
            if (!File.Exists(_path)) return new UserProfile();
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<UserProfile>(json) ?? new UserProfile();
        }
        catch (Exception)
        {
            return new UserProfile();
        }
    }

    public void Save(UserProfile profile)
    {
        var folder = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(folder);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _path, true);
    }
}
