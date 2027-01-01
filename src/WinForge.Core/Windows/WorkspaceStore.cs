using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinForge.Core.Windows;

public interface IWorkspaceStore
{
    IReadOnlyList<WorkspaceSnapshot> Load();
    void Save(IReadOnlyList<WorkspaceSnapshot> workspaces);
}

/// <summary>Keeps saved window layouts in a file, so they are still there after a restart.</summary>
public class WorkspaceStore : IWorkspaceStore
{
    private readonly string _path;
    private static readonly JsonSerializerOptions s_json = new() { Converters = { new NoHandles() } };

    public WorkspaceStore(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinForge", "workspaces.json");
    }

    public IReadOnlyList<WorkspaceSnapshot> Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<List<WorkspaceSnapshot>>(File.ReadAllText(_path), s_json) ?? new() : new List<WorkspaceSnapshot>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Array.Empty<WorkspaceSnapshot>();
        }
    }

    public void Save(IReadOnlyList<WorkspaceSnapshot> workspaces)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(workspaces, s_json));
    }

    // A window's handle means nothing once that window is closed. Another window may even get it.
    private class NoHandles : JsonConverter<IntPtr>
    {
        public override IntPtr Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) { reader.Skip(); return IntPtr.Zero; }
        public override void Write(Utf8JsonWriter writer, IntPtr value, JsonSerializerOptions options) => writer.WriteNumberValue(0);
    }
}
