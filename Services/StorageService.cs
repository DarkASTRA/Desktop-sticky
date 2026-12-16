using System.IO;
using System.Text;
using System.Text.Json;

namespace Sticky.Services;

public sealed record NotePlacement(double Left, double Top, double Width, double Height);

public sealed record NoteLoadResult(string Text, bool FileMissing, string? ErrorMessage);

public sealed record PlacementLoadResult(NotePlacement? Placement, bool FileMissing, string? ErrorMessage);

public sealed record SaveResult(bool Success, string? ErrorMessage);

public sealed class StorageService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string DataDirectory { get; }
    public string NoteFilePath { get; }
    public string PlacementFilePath { get; }
    public bool IsArchived => File.Exists(Path.Combine(DataDirectory, "archived"));

    public StorageService(string? customDataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(customDataDirectory))
        {
            DataDirectory = customDataDirectory;
        }
        else
        {
            var envDir = Environment.GetEnvironmentVariable("STICKY_DATA_DIR");
            DataDirectory = !string.IsNullOrWhiteSpace(envDir)
                ? envDir
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Sticky");
        }

        DataDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(DataDirectory));
        NoteFilePath = Path.Combine(DataDirectory, "note.txt");
        PlacementFilePath = Path.Combine(DataDirectory, "placement.json");
    }

    public IEnumerable<StorageService> GetAdditionalNotes()
    {
        var directory = Path.Combine(DataDirectory, "notes");
        try
        {
            return Directory.GetDirectories(directory)
                .Where(path => Guid.TryParseExact(Path.GetFileName(path), "N", out _))
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new StorageService(path));
        }
        catch (DirectoryNotFoundException)
        {
            return Array.Empty<StorageService>();
        }
    }

    public StorageService CreateNoteStorage() =>
        new(Path.Combine(DataDirectory, "notes", Guid.NewGuid().ToString("N")));

    public SaveResult Archive() => SaveSetting("archived", string.Empty);

    public string? ReadSetting(string name)
    {
        try
        {
            return File.ReadAllText(Path.Combine(DataDirectory, name), Encoding.UTF8);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public SaveResult SaveSetting(string name, string value)
    {
        try
        {
            AtomicWriteText(Path.Combine(DataDirectory, name), value);
            return new SaveResult(true, null);
        }
        catch (Exception ex)
        {
            return new SaveResult(false, $"Could not save '{name}': {ex.Message}");
        }
    }

    public NoteLoadResult LoadNote()
    {
        try
        {
            var text = File.ReadAllText(NoteFilePath, Encoding.UTF8);
            return new NoteLoadResult(text, FileMissing: false, ErrorMessage: null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new NoteLoadResult(string.Empty, FileMissing: true, ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new NoteLoadResult(
                string.Empty,
                FileMissing: false,
                ErrorMessage: $"Could not read note from '{NoteFilePath}': {ex.Message}");
        }
    }

    public SaveResult SaveNote(string content)
    {
        try
        {
            AtomicWriteText(NoteFilePath, content ?? string.Empty);
            return new SaveResult(true, null);
        }
        catch (Exception ex)
        {
            return new SaveResult(false, $"Could not save note to '{NoteFilePath}': {ex.Message}");
        }
    }

    public PlacementLoadResult LoadPlacement()
    {
        try
        {
            var json = File.ReadAllText(PlacementFilePath, Encoding.UTF8);
            var placement = JsonSerializer.Deserialize<NotePlacement>(json);
            if (placement is null ||
                !IsFinite(placement.Left) ||
                !IsFinite(placement.Top) ||
                !IsFinite(placement.Width) ||
                !IsFinite(placement.Height) ||
                placement.Width <= 0 ||
                placement.Height <= 0)
            {
                return new PlacementLoadResult(
                    null,
                    FileMissing: false,
                    ErrorMessage: $"Window placement in '{PlacementFilePath}' was invalid; using default position.");
            }

            return new PlacementLoadResult(placement, FileMissing: false, ErrorMessage: null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new PlacementLoadResult(null, FileMissing: true, ErrorMessage: null);
        }
        catch (JsonException)
        {
            return new PlacementLoadResult(
                null,
                FileMissing: false,
                ErrorMessage: $"Window placement in '{PlacementFilePath}' was malformed; using default position.");
        }
        catch (Exception ex)
        {
            return new PlacementLoadResult(
                null,
                FileMissing: false,
                ErrorMessage: $"Could not read window placement from '{PlacementFilePath}': {ex.Message}");
        }
    }

    public SaveResult SavePlacement(NotePlacement placement)
    {
        try
        {
            var json = JsonSerializer.Serialize(placement, JsonOptions);
            AtomicWriteText(PlacementFilePath, json);
            return new SaveResult(true, null);
        }
        catch (Exception ex)
        {
            return new SaveResult(false, $"Could not save window placement: {ex.Message}");
        }
    }

    private void AtomicWriteText(string targetPath, string content)
    {
        Directory.CreateDirectory(DataDirectory);
        var fileName = Path.GetFileName(targetPath);
        var tempPath = Path.Combine(DataDirectory, $"{fileName}.tmp.{Guid.NewGuid():N}");

        try
        {
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(targetPath))
            {
                File.Replace(tempPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, targetPath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Ignore best-effort cleanup failure.
                }
            }
        }
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
