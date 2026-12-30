using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Ai;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Scheduling;
using Tokama.Shared.Secrets;

namespace Tokama.Features.ApiKeys;

public enum KeyPageState
{
    /// <summary>No row: the four steps and the form.</summary>
    NoKey,

    /// <summary>A valid row: the working card.</summary>
    Working,

    /// <summary>A valid row and the replace form.</summary>
    Replace,

    /// <summary>A save that the account or the key's rights stopped: what to do, and the form.</summary>
    NotSaved,

    /// <summary>A valid row under a message: a check that did not pass, or a digest that could not be paid.</summary>
    Attention,

    /// <summary>An invalid row: why it stopped and the form.</summary>
    Stopped,

    /// <summary>A valid row whose model is no longer enabled: save the key again.</summary>
    ModelUnavailable,

    /// <summary>The confirm step before a delete.</summary>
    ConfirmDelete,
}

/// <summary>The save form. A handler parameter only; never a bound property of the page.</summary>
public sealed class SaveRequest
{
    public string? Key { get; set; }

    public string? Model { get; set; }

    /// <summary>
    /// ASP.NET Core writes every handler argument to the log at Trace level, with <c>ToString()</c>. A plain
    /// <c>string key</c> parameter would put the API key in that line.
    /// </summary>
    public override string ToString() => nameof(SaveRequest);
}

/// <summary>
/// The API key page. The key arrives inside <see cref="SaveRequest"/> only. It is never bound to a property of the
/// page, never rendered back, and leaves this class only through the provider check and the protector. "Check again"
/// takes no key: it reads the stored one.
/// </summary>
[RequestFormLimits(ValueCountLimit = 16, ValueLengthLimit = 4096)]
public sealed partial class IndexModel(
    ApiKeyStore store,
    StoredKeyCheck storedKey,
    LastKeyCheck lastCheck,
    AiRegistry registry,
    ISecretProtector secrets,
    TimeProvider time,
    ILogger<IndexModel> logger) : PageModel
{
    public KeyPageState State { get; private set; }

    public ApiKeyPageData Data { get; private set; } = new(null, null, null, null, null, 0, 0);

    public IAiProvider Provider { get; private set; } = null!;

    public ProviderCopyEntry Copy { get; private set; } = null!;

    public DateTimeOffset Now { get; private set; }

    /// <summary>The models the user may pick: enabled ones, the default first.</summary>
    public IReadOnlyList<AiModel> Models { get; private set; } = [];

    /// <summary>The model the form shows as chosen: the last one picked, else the saved one, else the default.</summary>
    public string SelectedModelId { get; private set; } = "";

    public string DefaultModelId => Models[0].Id;

    /// <summary>The text under the key field after a failed save.</summary>
    public string? FieldError { get; private set; }

    /// <summary>What the check that this request made said, or null when there is none to show.</summary>
    public KeyCheck? Result { get; private set; }

    private RememberedCheck? _remembered;

    /// <summary>What holds for the stored key: this request's check, else a remembered one that no run has disproved.</summary>
    public KeyCheck? Standing => Result
        ?? (_remembered is { Outcome: not KeyCheck.Works } last && !(Data.LastPaidAt > last.At) ? last.Outcome : null);

    /// <summary>When a digest stopped for lack of credit, unless a later check worked.</summary>
    public DateTimeOffset? StoppedAt =>
        _remembered is { Outcome: KeyCheck.Works } last && Data.DigestStoppedAt <= last.At ? null : Data.DigestStoppedAt;

    public bool NeedsAttention => Standing is { } standing ? standing != KeyCheck.Works : StoppedAt is not null;

    /// <summary>When the provider last accepted a test request: a remembered check, else the save, which passed one.</summary>
    public DateTimeOffset AcceptedAt => _remembered is { Outcome: KeyCheck.Works } last ? last.At : Data.Key!.CheckedAt;

    /// <summary>A digest used the key after the last known check, which says more than the check.</summary>
    public bool ShowLastUsed =>
        Data.LastUsed is { } used && !(_remembered is { Outcome: KeyCheck.Works } last && used <= last.At);

    /// <summary>False when the stored key's model is no longer one a digest can use.</summary>
    private bool ModelEnabled =>
        Data.Key is { } row && registry.Find(row.Provider)?.Models.Any(m => m.Enabled && m.Id == row.Model) == true;

    /// <summary>True when the stored key works for digests, so a failed save leaves it in use.</summary>
    public bool KeyInUse => Data.Key is { Status: ApiKeyStatus.Valid } && ModelEnabled;

    public string When(DateTimeOffset at) => TimeText.When(at, Now, Data.TimeZone);

    public string? SpendLine => SpendText.Line(Data.SpentThisMonth, Data.SpentLastMonth, Now, Copy.Vendor);

    public string ModelName(string id) => Provider.Models.FirstOrDefault(m => m.Id == id)?.DisplayName ?? id;

    public async Task<IActionResult> OnGetAsync(string? replace, string? delete, CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return BadRequest();
        }

        State = Resolve(replace == "1", delete == "1", failedSave: false);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync([FromForm] SaveRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModelState.Clear();   // drops the raw form values the binder keeps
        if (!await LoadAsync(ct))
        {
            return BadRequest();
        }

        string modelId;
        if (string.IsNullOrEmpty(request.Model))
        {
            modelId = DefaultModelId;
        }
        else if (Models.Any(m => m.Id == request.Model))
        {
            modelId = request.Model;
        }
        else
        {
            return BadRequest();
        }

        SelectedModelId = modelId;

        var (shapeOk, trimmed) = ApiKeyShape.Check(request.Key);
        if (!shapeOk)
        {
            FieldError = WithCurrentKeyNote("That doesn’t look like an API key. Paste the whole key, with no spaces.");
            return FailedSave();
        }

        var check = await Provider.CheckKeyAsync(trimmed, modelId, ct);
        if (check != KeyCheck.Works)
        {
            LogCheckFailed(logger, check);
            switch (check)
            {
                case KeyCheck.Refused:
                    FieldError = WithCurrentKeyNote(
                        $"{Copy.Vendor} refused this key. Copy all of it and paste it again. If it has expired, create a new one.");
                    break;
                case KeyCheck.Unknown:
                    FieldError = WithCurrentKeyNote(
                        "Couldn’t check the key just now, so it is not saved. That says nothing about your key or your credit. " +
                        "Paste it again in a minute. If this continues, create a new key for one workspace.");
                    break;
                default:
                    Result = check;
                    break;
            }

            return FailedSave();
        }

        var stored = secrets.Protect(SecretNames.ApiKey, trimmed);
        await store.SaveAsync(Provider.Id, modelId, stored, trimmed[^4..], ct);
        LogSaved(logger, Provider.Id, modelId);
        return LocalRedirect("/settings/api-key");
    }

    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return BadRequest();
        }

        var check = await storedKey.RunAsync(ct);
        if (check is { } outcome)
        {
            if (outcome != KeyCheck.Works)
            {
                LogCheckFailed(logger, outcome);
            }

            if (Data.Key is { } checkedKey)
            {
                lastCheck.Remember(checkedKey.CheckedAt, outcome);
            }
        }

        await LoadAsync(ct);   // the row may be invalid now
        Result = check == KeyCheck.Refused ? null : check;   // the row says refused from here on
        State = Resolve(replace: false, delete: false, failedSave: false);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        var rows = await store.DeleteAsync(ct);
        LogDeleted(logger, rows);
        return LocalRedirect("/settings/api-key");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (registry.Providers.Count == 0)
        {
            return false;
        }

        Provider = registry.Providers[0];
        Copy = ProviderCopy.For(Provider.Id);
        Models = [.. Provider.Models.Where(m => m.Enabled)];
        if (Models.Count == 0)
        {
            return false;
        }

        Now = time.GetUtcNow();
        Data = await store.ReadAsync(ct);
        _remembered = Data.Key is { } stored ? lastCheck.For(stored.CheckedAt) : null;
        SelectedModelId = Data.Key is { } row && Models.Any(m => m.Id == row.Model) ? row.Model : DefaultModelId;
        return true;
    }

    private PageResult FailedSave()
    {
        State = Resolve(replace: false, delete: false, failedSave: true);
        return Page();
    }

    private KeyPageState Resolve(bool replace, bool delete, bool failedSave)
    {
        if (failedSave && Result is not null)
        {
            return KeyPageState.NotSaved;
        }

        if (Data.Key is not { } key)
        {
            return KeyPageState.NoKey;
        }

        if (delete)
        {
            return KeyPageState.ConfirmDelete;
        }

        if (key.Status == ApiKeyStatus.Invalid)
        {
            return KeyPageState.Stopped;
        }

        if (!ModelEnabled)
        {
            return KeyPageState.ModelUnavailable;
        }

        if (replace || failedSave)
        {
            return KeyPageState.Replace;
        }

        return NeedsAttention ? KeyPageState.Attention : KeyPageState.Working;
    }

    private string WithCurrentKeyNote(string text) => KeyInUse ? text + " Your current key is still in use." : text;

    [LoggerMessage(Level = LogLevel.Information, Message = "API key saved: provider {Provider}, model {Model}")]
    private static partial void LogSaved(ILogger logger, string provider, string model);

    [LoggerMessage(Level = LogLevel.Information, Message = "API key check: {Outcome}")]
    private static partial void LogCheckFailed(ILogger logger, KeyCheck outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "API key deleted: {Rows} rows")]
    private static partial void LogDeleted(ILogger logger, int rows);
}
