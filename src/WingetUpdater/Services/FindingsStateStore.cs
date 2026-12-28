using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface IFindingsStateStore
{
    FindingsState Load();
    void Save(FindingsState state);
}

/// <summary>
/// Keeps acknowledged findings in the data folder. Any failure means "nothing acknowledged",
/// so a finding can come back too early but can never stay hidden by mistake.
/// </summary>
public sealed class FindingsStateStore(string filePath) : IFindingsStateStore
{
    public const string FileName = "findings-state.json";
    private const long MaxFileSizeBytes = 1024 * 1024;
    private const int Attempts = 3;
    private const int RetryDelayMs = 40;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public string DamagedFilePath => filePath + ".bad";

    public FindingsState Load()
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return new FindingsState();
            }

            if (Retry(Read) is { } state)
            {
                return state;
            }

            Retry(() =>
            {
                File.Move(filePath, DamagedFilePath, overwrite: true);
                return true;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not readable now.
        }

        return new FindingsState();
    }

    public void Save(FindingsState state)
    {
        string temp = filePath + ".tmp";
        try
        {
            string? directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(state, SerializerOptions);
            Retry(() =>
            {
                File.WriteAllText(temp, json);
                File.Move(temp, filePath, overwrite: true);
                return true;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not writable: the state holds until the app is closed.
        }
    }

    /// <returns><c>null</c> when the file is damaged.</returns>
    private FindingsState? Read()
    {
        if (new FileInfo(filePath).Length > MaxFileSizeBytes)
        {
            return null;
        }

        string json = File.ReadAllText(filePath);
        try
        {
            var state = JsonSerializer.Deserialize<FindingsState>(json, SerializerOptions);
            return state is { Schema: 1, Acknowledgements: not null, Notified: not null }
                && state.Acknowledgements.All(a => a is { State.Code: not null, Fingerprint: not null }
                    && a.State.Items?.Contains(null!) != true)
                    ? state
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static T Retry<T>(Func<T> action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (attempt < Attempts && ex is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(RetryDelayMs);
            }
        }
    }
}
