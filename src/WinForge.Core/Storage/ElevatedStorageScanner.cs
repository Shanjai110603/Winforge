using System.Text.Json;
using WinForge.Common.IPC;
using WinForge.Core.IPC;

namespace WinForge.Core.Storage;

public interface IElevatedStorageScanner
{
    /// <summary>Scans as administrator. Null if the user declined. The scan only reads.</summary>
    Task<StorageScanResult?> ScanAsync(string rootPath, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}

public class ElevatedStorageScanner : IElevatedStorageScanner
{
    private readonly IBrokerClient _broker;

    public ElevatedStorageScanner(IBrokerClient broker)
    {
        _broker = broker;
    }

    public async Task<StorageScanResult?> ScanAsync(string rootPath, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!await _broker.EnsureBrokerRunningAsync()) return null;

        var parameters = JsonSerializer.Serialize(new StorageScanParams(rootPath));
        var response = await _broker.SendRequestAsync(BrokerMethods.ScanStorage, parameters, cancellationToken, progress);
        if (!response.Success || response.ResultJson == null)
            throw new IOException(response.ErrorMessage ?? "The administrator scan returned nothing.");
        return StorageScanResult.FromJson(response.ResultJson);
    }
}
