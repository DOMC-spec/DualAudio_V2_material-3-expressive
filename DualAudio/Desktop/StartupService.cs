using DualAudio.Profiles;
using Microsoft.Win32;
using System.IO;

namespace DualAudio.Desktop;

/// <summary>One application-owned, current-user login entry. No registry access on construction.</summary>
public interface IStartupEntry
{
    string? Read();
    void Set(string command);
    void Remove();
}

public sealed class StartupService(IStartupEntry entry, Func<string> executablePath)
{
    public static StartupService CreateWindows() => new(new WindowsEntry(), () =>
    {
        // A framework-dependent developer run may use dotnet.exe as its host.
        var path = Environment.ProcessPath;
        if (path is not null && !string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return path;
        var appHost = Path.Combine(AppContext.BaseDirectory, "DualAudio.exe");
        return File.Exists(appHost) ? appHost : throw new InvalidOperationException("Не найден DualAudio.exe.");
    });

    /// <summary>Call ONLY from an explicit change in settings, never while loading saved preferences.</summary>
    public void SetRunAtLogonFromUser(bool enabled, ProfileLoadStatus storage, Action savePreferences)
    {
        if (storage is ProfileLoadStatus.Unavailable or ProfileLoadStatus.UnsupportedVersion)
            throw new InvalidOperationException("Файл настроек недоступен или создан более новой версией. Автозапуск не изменён.");

        var before = entry.Read();
        var ownCommand = enabled || before != null ? OwnCommand() : null;
        if (before is not null && !string.Equals(before, ownCommand, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Имя DualAudio в автозапуске уже занято другой командой. Запись оставлена без изменений.");
        var after = enabled ? before ?? ownCommand : null;
        if (before == after) { savePreferences(); return; }
        Write(after);
        try { savePreferences(); }
        catch (Exception saveError)
        {
            try
            {
                if (entry.Read() != after)
                    throw new InvalidOperationException("Запись автозапуска уже изменена другим приложением.");
                Write(before);
            }
            catch (Exception rollbackError)
            {
                throw new InvalidOperationException($"{saveError.Message} Не удалось вернуть прежний автозапуск: {rollbackError.Message}", saveError);
            }
            throw;
        }
    }

    private void Write(string? value)
    {
        if (value is null) entry.Remove();
        else entry.Set(value);
    }

    private string OwnCommand()
    {
        var path = executablePath();
        if (string.IsNullOrWhiteSpace(path) || path.Contains('"') || path.Any(char.IsControl) ||
            !Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Для автозапуска нужен полный путь к исполняемому файлу.", nameof(executablePath));

        var command = $"\"{Path.GetFullPath(path)}\"";
        if (command.Length > 260)
            throw new ArgumentException("Путь к приложению слишком длинный для автозапуска Windows.", nameof(executablePath));
        return command;
    }

    private sealed class WindowsEntry : IStartupEntry
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "DualAudio";

        public string? Read()
        {
            using var run = Registry.CurrentUser.OpenSubKey(Key);
            if (run == null || !run.GetValueNames().Contains(Name, StringComparer.OrdinalIgnoreCase)) return null;
            if (run.GetValueKind(Name) != RegistryValueKind.String ||
                run.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command)
                throw new InvalidOperationException("Запись DualAudio другого типа. Автозапуск не изменён.");
            return command;
        }

        public void Set(string command)
        {
            using var run = Registry.CurrentUser.CreateSubKey(Key, writable: true);
            run.SetValue(Name, command, RegistryValueKind.String);
        }

        public void Remove()
        {
            // Disabling does not create a missing key or change unrelated startup entries.
            using var run = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            run?.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
