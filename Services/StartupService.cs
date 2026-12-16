using Microsoft.Win32;

namespace Sticky.Services;

public sealed record StartupStateResult(bool IsEnabled, string? ErrorMessage, bool HasRegistration = false);

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "Sticky";
    public const string StartupArgument = "--startup";

    public static string? GetExecutablePath() => Environment.ProcessPath;

    public StartupStateResult GetState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var rawValue = key?.GetValue(AppValueName) as string;
            bool registered = !string.IsNullOrWhiteSpace(rawValue);
            bool enabled = registered && string.Equals(rawValue, GetCommand(), StringComparison.OrdinalIgnoreCase);
            return new StartupStateResult(enabled, null, registered);
        }
        catch (Exception ex)
        {
            return new StartupStateResult(false, $"Could not read startup setting: {ex.Message}");
        }
    }

    public StartupStateResult SetEnabled(bool enable)
    {
        try
        {
            var command = GetCommand();
            if (enable && (command is null || command.Length > 260))
            {
                return new StartupStateResult(false, "Windows startup requires a valid executable path and a command of 260 characters or fewer.");
            }

            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (key is null)
            {
                return new StartupStateResult(false, "Could not open the Windows startup registry key.");
            }

            if (enable)
            {
                key.SetValue(AppValueName, command!, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }

            return GetState();
        }
        catch (Exception ex)
        {
            var current = GetState();
            return new StartupStateResult(
                current.IsEnabled,
                $"Could not update Windows startup setting: {ex.Message}",
                current.HasRegistration);
        }
    }

    private static string? GetCommand() => GetExecutablePath() is { } path
        ? $"\"{path}\" {StartupArgument}"
        : null;
}
