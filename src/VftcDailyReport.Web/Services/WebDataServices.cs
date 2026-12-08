using VftcDailyReport.Data;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Web.Services;

/// <summary>Records for the web UI: the store does the work, then everyone watching is told (SignalR).</summary>
public sealed class WebEntryService(EntryStore store, WebSessionService session, RecordBroadcaster broadcaster) : IEntryService
{
    public async Task<IReadOnlyList<EntryDto>> GetAsync(string module, DateOnly from, DateOnly to)
    {
        var actor = await session.GetActorAsync();
        return await store.GetAsync(actor, module, from, to);
    }

    public async Task<EntryDto> CreateAsync(EntryInput input)
    {
        var actor = await session.GetActorAsync();
        var saved = await store.CreateAsync(actor, input);
        await broadcaster.PublishAsync(new RecordChange(saved.Module, saved.EntryDate, "created", actor.FullName));
        return saved;
    }

    public async Task<EntryDto> UpdateAsync(int id, EntryInput input)
    {
        var actor = await session.GetActorAsync();
        var saved = await store.UpdateAsync(actor, id, input);
        await broadcaster.PublishAsync(new RecordChange(saved.Module, saved.EntryDate, "updated", actor.FullName));
        return saved;
    }

    public async Task DeleteAsync(int id)
    {
        var actor = await session.GetActorAsync();
        var removed = await store.DeleteAsync(actor, id);
        await broadcaster.PublishAsync(new RecordChange(removed.Module, removed.EntryDate, "deleted", actor.FullName));
    }

    public async Task<IReadOnlyList<EntryDto>> GetRecentAsync(int count)
    {
        await session.GetActorAsync();
        return await store.GetRecentAsync(count);
    }

    public async Task<TotalsSummary> GetTotalsAsync(DateOnly from, DateOnly to)
    {
        await session.GetActorAsync();
        return await store.GetTotalsAsync(from, to);
    }

    public async Task<DateOnly?> GetLastEntryDateAsync(DateOnly before)
    {
        await session.GetActorAsync();
        return await store.GetLastEntryDateAsync(before);
    }

    public async Task<IReadOnlyList<DateOnly>> GetDatesWithDataAsync(DateOnly before)
    {
        await session.GetActorAsync();
        return await store.GetDatesWithDataAsync(before);
    }
}

public sealed class WebUserAdminService(UserStore store, WebSessionService session) : IUserAdminService
{
    public async Task<IReadOnlyList<UserDto>> GetUsersAsync() => await store.ListAsync(await session.GetActorAsync());
    public async Task<UserDto> CreateAsync(UserEditModel model) => await store.CreateAsync(await session.GetActorAsync(), model);
    public async Task<UserDto> UpdateAsync(int id, UserEditModel model) => await store.UpdateAsync(await session.GetActorAsync(), id, model);
}

/// <summary>Items and the तपसिल setup; an admin's change is announced so every open screen reloads it.</summary>
public sealed class WebCatalogService(CatalogStore store, WebSessionService session, RecordBroadcaster broadcaster) : ICatalogService
{
    public async Task<ModuleCatalog> GetCatalogAsync()
    {
        await session.GetActorAsync();
        return await store.GetAsync();
    }

    public async Task<ModuleDefinition> SaveItemAsync(ItemEditModel model)
    {
        var saved = await store.SaveItemAsync(await session.GetActorAsync(), model);
        await broadcaster.PublishSetupAsync(SetupChange.Items);
        return saved;
    }

    public async Task ReorderItemsAsync(IReadOnlyList<int> ids)
    {
        await store.ReorderAsync(await session.GetActorAsync(), ids);
        await broadcaster.PublishSetupAsync(SetupChange.Items);
    }

    public async Task DeleteItemAsync(int id)
    {
        await store.DeleteItemAsync(await session.GetActorAsync(), id);
        await broadcaster.PublishSetupAsync(SetupChange.Items);
    }

    public async Task<IReadOnlyList<TapasilLine>> GetTapasilLinesAsync()
    {
        await session.GetActorAsync();
        return await store.GetTapasilLinesAsync();
    }

    public async Task SaveTapasilLinesAsync(IReadOnlyList<TapasilLine> lines)
    {
        await store.SaveTapasilLinesAsync(await session.GetActorAsync(), lines);
        await broadcaster.PublishSetupAsync(SetupChange.Report);
    }

    public async Task<LetterPadModel> GetLetterPadAsync()
    {
        await session.GetActorAsync();
        return await store.GetLetterPadAsync();
    }

    public async Task SaveLetterPadAsync(LetterPadModel model)
    {
        await store.SaveLetterPadAsync(await session.GetActorAsync(), model);
        await broadcaster.PublishSetupAsync(SetupChange.LetterPad);
    }
}

/// <summary>Forwards live changes to one browser tab's components; stops when the tab's circuit ends.</summary>
public sealed class WebRecordEvents : IRecordEvents, IDisposable
{
    private readonly RecordBroadcaster _broadcaster;

    public WebRecordEvents(RecordBroadcaster broadcaster)
    {
        _broadcaster = broadcaster;
        _broadcaster.Changed += Forward;
        _broadcaster.SetupChanged += ForwardSetup;
    }

    public event Action<RecordChange>? Changed;
    public event Action<SetupChange>? SetupChanged;

    private void Forward(RecordChange change) => Changed?.Invoke(change);
    private void ForwardSetup(SetupChange change) => SetupChanged?.Invoke(change);

    public void Dispose()
    {
        _broadcaster.Changed -= Forward;
        _broadcaster.SetupChanged -= ForwardSetup;
    }
}
