using Microsoft.JSInterop;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Web.Services;

/// <summary>
/// Files in the browser (wwwroot/js/files.js). In Chrome / Edge on https or localhost the File System Access API lets
/// the app save straight back over the workbook the user picked; elsewhere the result is downloaded.
/// </summary>
public sealed class BrowserFileHost(IJSRuntime js) : IFileHost, IAsyncDisposable
{
    private const long MaxFileBytes = 60 * 1024 * 1024;
    private IJSObjectReference? _module;
    private bool? _supportsWriteBack;

    private async Task<IJSObjectReference> ModuleAsync() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/files.js");

    public bool SupportsWriteBack => _supportsWriteBack ?? false;

    public async Task<PickedFile?> PickExcelAsync(bool wantWriteBack)
    {
        var module = await ModuleAsync();
        _supportsWriteBack = await module.InvokeAsync<bool>("supportsWriteBack");
        var picked = await module.InvokeAsync<PickResult?>("pickExcel", wantWriteBack && _supportsWriteBack == true);
        if (picked is null) return null;

        await using var streamRef = await module.InvokeAsync<IJSStreamReference>("readPicked", picked.Id);
        await using var stream = await streamRef.OpenReadStreamAsync(MaxFileBytes);
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return new PickedFile
        {
            Name = picked.Name,
            Content = memory.ToArray(),
            WriteHandle = picked.Writable ? picked.Id : null,
        };
    }

    public async Task<bool> WriteBackAsync(PickedFile file, byte[] content)
    {
        if (file.WriteHandle is not string id) return false;
        var module = await ModuleAsync();
        using var streamRef = new DotNetStreamReference(new MemoryStream(content));
        return await module.InvokeAsync<bool>("writePicked", id, streamRef);
    }

    public async Task<string?> SaveAsync(string fileName, byte[] content, string contentType)
    {
        var module = await ModuleAsync();
        using var streamRef = new DotNetStreamReference(new MemoryStream(content));
        await module.InvokeVoidAsync("download", fileName, contentType, streamRef);
        return fileName;
    }

    public async Task PrintAsync() => await js.InvokeVoidAsync("print");

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try { await _module.DisposeAsync(); } catch (JSDisconnectedException) { }
        }
    }

    private sealed record PickResult(string Id, string Name, bool Writable);
}

/// <summary>Preferences in the browser's localStorage.</summary>
public sealed class BrowserPreferenceStore(IJSRuntime js) : IPreferenceStore
{
    public async Task<string?> GetAsync(string key) => await js.InvokeAsync<string?>("localStorage.getItem", key);
    public async Task SetAsync(string key, string value) => await js.InvokeVoidAsync("localStorage.setItem", key, value);
}
