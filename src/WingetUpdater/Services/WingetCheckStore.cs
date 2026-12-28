using System.IO;
using System.Text.Json;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface IWingetCheckStore
{
    WingetCheck? Load();
    void Save(WingetCheck check);
}

/// <summary>Keeps the last successful winget check in the data folder. A missing or damaged file means "no check yet".</summary>
public sealed class WingetCheckStore(string filePath) : IWingetCheckStore
{
    public const string FileName = "winget-check.json";
    private const long MaxFileSizeBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public WingetCheck? Load()
    {
        try
        {
            var file = new FileInfo(filePath);
            if (!file.Exists || file.Length > MaxFileSizeBytes)
            {
                return null;
            }

            var check = JsonSerializer.Deserialize<WingetCheck>(File.ReadAllText(filePath), SerializerOptions);
            return check is { Schema: 1, Packages: not null }
                && check.CheckedAt != default
                && check.Packages.All(p => p is { Id: not null, Name: not null })
                    ? check
                    : null;
        }
        catch
        {
            return null;
        }
    }

    public void Save(WingetCheck check)
    {
        string temp = filePath + ".tmp";
        try
        {
            string? directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(temp, JsonSerializer.Serialize(check, SerializerOptions));
            File.Move(temp, filePath, overwrite: true);
        }
        catch
        {
            // Not writable: findings still use the check held in memory.
        }
    }
}
