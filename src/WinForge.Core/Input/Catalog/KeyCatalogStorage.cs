using System.Text.Json;

namespace WinForge.Core.Input.Catalog;

public interface IKeyCatalogStorage
{
    DeviceCalibratedProfile GetProfile(string deviceId, string deviceName);
    Task<DeviceCalibratedProfile> GetProfileAsync(string deviceId, string deviceName);
    Task SaveProfileAsync(DeviceCalibratedProfile profile);
    Task ClearCalibrationAsync(string deviceId);
}

public class KeyCatalogStorage : IKeyCatalogStorage
{
    private readonly string _storageDir;
    private readonly Dictionary<string, DeviceCalibratedProfile> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public KeyCatalogStorage(string? customStorageDir = null)
    {
        _storageDir = customStorageDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinForge",
            "profiles",
            "devices");

        if (!Directory.Exists(_storageDir))
        {
            Directory.CreateDirectory(_storageDir);
        }
    }

    public DeviceCalibratedProfile GetProfile(string deviceId, string deviceName)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(deviceId, out var cached))
            {
                return cached;
            }
        }

        var safeId = SanitizeFileName(deviceId);
        var filePath = Path.Combine(_storageDir, $"{safeId}.json");

        if (File.Exists(filePath))
        {
            try
            {
                var json = File.ReadAllText(filePath);
                var profile = JsonSerializer.Deserialize<DeviceCalibratedProfile>(json);
                if (profile != null)
                {
                    lock (_lock)
                    {
                        _cache[deviceId] = profile;
                    }
                    return profile;
                }
            }
            catch { }
        }

        // Check for legacy transient files (e.g. KB_65599.json) to migrate
        var migrated = TryMigrateLegacyProfile(deviceId, deviceName);
        if (migrated != null)
        {
            lock (_lock)
            {
                _cache[deviceId] = migrated;
            }
            return migrated;
        }

        // Return new default profile
        var newProfile = new DeviceCalibratedProfile
        {
            DeviceId = deviceId,
            DeviceName = deviceName
        };

        lock (_lock)
        {
            _cache[deviceId] = newProfile;
        }

        return newProfile;
    }

    public Task<DeviceCalibratedProfile> GetProfileAsync(string deviceId, string deviceName)
    {
        return Task.FromResult(GetProfile(deviceId, deviceName));
    }

    private DeviceCalibratedProfile? TryMigrateLegacyProfile(string targetDeviceId, string deviceName)
    {
        try
        {
            if (!Directory.Exists(_storageDir)) return null;

            var prefix = targetDeviceId.Split('_')[0]; // KB, MS, TP
            var files = Directory.GetFiles(_storageDir, $"{prefix}_*.json");

            foreach (var file in files)
            {
                var fileName = Path.GetFileNameWithoutExtension(file);
                // Check if this is a transient numeric ID like KB_65599 or MS_65620
                var parts = fileName.Split('_');
                if (parts.Length == 2 && long.TryParse(parts[1], out _))
                {
                    try
                    {
                        var json = File.ReadAllText(file);
                        var legacy = JsonSerializer.Deserialize<DeviceCalibratedProfile>(json);
                        if (legacy != null && (string.Equals(legacy.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase) ||
                                              legacy.DeviceName.Contains(deviceName, StringComparison.OrdinalIgnoreCase) ||
                                              deviceName.Contains(legacy.DeviceName, StringComparison.OrdinalIgnoreCase)))
                        {
                            legacy.DeviceId = targetDeviceId;
                            legacy.DeviceName = deviceName;

                            // Save migrated permanent profile
                            var safeTarget = SanitizeFileName(targetDeviceId);
                            var targetPath = Path.Combine(_storageDir, $"{safeTarget}.json");
                            var newJson = JsonSerializer.Serialize(legacy, new JsonSerializerOptions { WriteIndented = true });
                            File.WriteAllText(targetPath, newJson);

                            // Delete obsolete transient file
                            try { File.Delete(file); } catch { }

                            return legacy;
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        return null;
    }

    public async Task SaveProfileAsync(DeviceCalibratedProfile profile)
    {
        lock (_lock)
        {
            _cache[profile.DeviceId] = profile;
        }

        var safeId = SanitizeFileName(profile.DeviceId);
        var filePath = Path.Combine(_storageDir, $"{safeId}.json");

        try
        {
            var json = JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(filePath, json).ConfigureAwait(false);
        }
        catch { }
    }

    public Task ClearCalibrationAsync(string deviceId)
    {
        lock (_lock)
        {
            _cache.Remove(deviceId);
        }

        var safeId = SanitizeFileName(deviceId);
        var filePath = Path.Combine(_storageDir, $"{safeId}.json");

        if (File.Exists(filePath))
        {
            try { File.Delete(filePath); } catch { }
        }

        return Task.CompletedTask;
    }

    private static string SanitizeFileName(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(input.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
