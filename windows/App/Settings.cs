using System.Text.Json;

namespace AutoHangulEnglish.App;

/// <summary>%APPDATA%\AutoHangulEnglish\settings.json. Holds no typed text except words the user undid.</summary>
internal sealed class Settings
{
    public bool Enabled { get; set; } = true;
    public List<string> ExcludedApps { get; set; } = new()
    {
        // Password managers, remote desktops and virtual machines.
        "keepass", "keepassxc", "1password", "bitwarden", "mstsc", "vmware", "vmware-vmx", "virtualboxvm", "parsecd", "anydesk", "teamviewer",
    };
    public List<string> Exceptions { get; set; } = new();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoHangulEnglish");
    public static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception e) when (e is JsonException or IOException) { }
        return new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, true);
    }
}
