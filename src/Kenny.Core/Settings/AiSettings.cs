using System.Security.Cryptography;
using Kenny.Core.Access;
using Kenny.Core.Configuration;
using Kenny.Core.Ocr;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Settings;

/// <summary>Manages this installation's AI mode and write-only Mistral credential.</summary>
public sealed partial class AiSettings(
    AccountService accounts,
    SettingsStore store,
    SettingsOverlay overlay,
    IOptionsMonitor<KennyOptions> options,
    IDataProtectionProvider protection,
    ILogger<AiSettings> logger) : IDisposable
{
    readonly IDataProtector _protector = protection.CreateProtector("Kenny.Settings.MistralApiKey.v1");
    readonly SemaphoreSlim _write = new(1, 1);

    /// <summary>Whether an administrator has confirmed an AI choice, including an explicit return to the deployment default.</summary>
    public bool HasSavedChoice => store.Ai is not null;

    /// <summary>Returns the editable configuration only to a currently authorized administrator.</summary>
    public async Task<AiSettingsState?> ReadAsync(SignedInUser? caller, CancellationToken cancellationToken)
    {
        if (await AdminAsync(caller, cancellationToken).ConfigureAwait(false) is null)
            return null;
        var ai = options.CurrentValue.Ai;
        return new(ai.Provider, ai.Provider == AiProvider.Local ? ai.Local : store.Ai?.Local ?? ai.Local);
    }

    /// <summary>Changes the mode and optionally replaces the key. A null mode restores deployment configuration.</summary>
    public async Task<SettingsSaveResult> SaveAsync(SignedInUser? caller, string? provider, string? key, LocalAiOptions? local,
        CancellationToken cancellationToken) =>
        await SaveCoreAsync(caller, provider, key, local, expected: null, cancellationToken).ConfigureAwait(false);

    /// <summary>Applies an explicit review of the current runtime configuration; never implicitly activates remote OCR.</summary>
    public Task<SettingsSaveResult> ConfirmAsync(SignedInUser? caller, string? provider, string? key, LocalAiOptions? local,
        KennyOptions expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return SaveCoreAsync(caller, provider, key, local, expected, cancellationToken);
    }

    /// <summary>Describes the proposed mode without credentials or network activity.</summary>
    public AiCapabilities Preview(KennyOptions expected, string? provider, LocalAiOptions? local) =>
        AiCapabilities.From(Candidate(expected, provider, local));

    KennyOptions Candidate(KennyOptions effective, string? provider, LocalAiOptions? local)
    {
        var candidate = SettingsEditor.Clone(effective);
        candidate.Ai.Provider = provider ?? overlay.AiProviderDefault;
        candidate.Ai.Local = local ?? overlay.LocalAiDefault;
        return candidate;
    }

    async Task<SettingsSaveResult> SaveCoreAsync(SignedInUser? caller, string? provider, string? key, LocalAiOptions? local,
        KennyOptions? expected, CancellationToken cancellationToken)
    {
        await _write.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await AdminAsync(caller, cancellationToken).ConfigureAwait(false) is not { } admin)
                return new([SettingsProblem.AiAdminRequired]);
            if (provider is not (null or AiProvider.None or AiProvider.Mistral or AiProvider.Local))
                return new([SettingsProblem.AiProvider]);

            var effective = options.CurrentValue;
            if (expected is not null && !ReferenceEquals(effective, expected))
                return new([SettingsProblem.AiSettingsChanged]);
            var candidate = Candidate(effective, provider, null);
            if (CheckConfirmation(expected, candidate) is { } problemBeforeWrite)
                return new([problemBeforeWrite]);
            var current = store.Ai;
            var savedLocal = current?.Local;
            if (provider == AiProvider.Local)
            {
                if (LocalAiOptions.ParseEndpoint(local?.Endpoint?.Trim()) is not { } endpoint)
                    return new([SettingsProblem.AiLocalEndpoint]);
                var model = local?.Model?.Trim();
                if (model is null || !LocalAiOptions.IsValidModel(model))
                    return new([SettingsProblem.AiLocalModel]);
                savedLocal = new LocalAiOptions { Endpoint = endpoint.AbsoluteUri, Model = model };
                candidate.Ai.Local = savedLocal;
            }
            if (KennyOptionsValidator.Check(candidate) is { Count: > 0 } errors)
            {
                LogInvalidConfiguration(string.Join(" ", errors));
                return new([SettingsProblem.InvalidConfiguration]);
            }

            var replacement = key?.Trim();
            var host = OfficialMistralHost(Uri.TryCreate(candidate.Ai.Url, UriKind.Absolute, out var mistralEndpoint) ? mistralEndpoint : null);
            if (provider == AiProvider.Mistral && host is null)
                return new([SettingsProblem.AiKeyEndpoint]);
            if (!string.IsNullOrEmpty(replacement))
            {
                if (provider != AiProvider.Mistral || host is null)
                    return new([SettingsProblem.AiKeyEndpoint]);
                if (replacement.Length > 512 || replacement.Any(c => c is <= ' ' or > '~'))
                    return new([SettingsProblem.AiKeyInvalid]);
                try
                {
                    current = new(provider, _protector.CreateProtector(host).Protect(replacement), host);
                }
                catch (CryptographicException)
                {
                    LogKeyProtectionFailed();
                    return new([SettingsProblem.AiKeyProtectionFailed]);
                }
            }
            if (provider == AiProvider.Mistral && string.IsNullOrEmpty(replacement))
            {
                var existing = current is { ProtectedKey: not null } && current.KeyHost == host
                    ? Unprotect(current.ProtectedKey, host)
                    : string.IsNullOrWhiteSpace(candidate.Ai.KeyFile) ? null
                        : await MistralKey.ReadAsync(candidate.Ai.KeyFile, cancellationToken).ConfigureAwait(false);
                if (existing is null)
                    return new([SettingsProblem.AiKeyRequired]);
            }

            var problem = await store.SaveAiAsync(new(provider, current?.ProtectedKey, current?.KeyHost, savedLocal), admin.Username,
                () => CheckConfirmation(expected, candidate), cancellationToken)
                .ConfigureAwait(false);
            return problem is { } rejected ? new([rejected]) : SettingsSaveResult.Ok;
        }
        finally
        {
            _write.Release();
        }

    }

    SettingsProblem? CheckConfirmation(KennyOptions? expected, KennyOptions candidate)
    {
        if (expected is null)
            return null;
        var current = options.CurrentValue;
        if (!ReferenceEquals(current, expected))
            return SettingsProblem.AiSettingsChanged;
        return !AiCapabilities.UsesRemoteRecognition(current) && AiCapabilities.UsesRemoteRecognition(candidate)
            ? SettingsProblem.AiWouldEnableRemoteOcr : null;
    }

    internal string? ReadKey(Uri? destination, out bool hasSavedKey)
    {
        var saved = store.Ai;
        var host = OfficialMistralHost(destination);
        hasSavedKey = host is not null && saved?.KeyHost == host && saved.ProtectedKey is not null;
        return hasSavedKey ? Unprotect(saved?.ProtectedKey, host) : null;
    }

    string? Unprotect(string? protectedKey, string? host)
    {
        if (protectedKey is null || host is null)
            return null;
        try
        {
            return _protector.CreateProtector(host).Unprotect(protectedKey);
        }
        catch (CryptographicException)
        {
            LogKeyUnavailable();
            return null;
        }
    }

    internal static string? OfficialMistralHost(Uri? destination) =>
        destination is
        {
            IsAbsoluteUri: true,
            Scheme: "https",
            IsDefaultPort: true,
            UserInfo.Length: 0,
            Host: "api.mistral.ai" or "api.eu.mistral.ai",
        } ? destination.Host : null;

    async Task<SignedInUser?> AdminAsync(SignedInUser? caller, CancellationToken cancellationToken) =>
        caller is not null && await accounts.CurrentAsync(caller.Id, caller.SecurityStamp, cancellationToken).ConfigureAwait(false)
            is { IsAdmin: true } admin ? admin : null;

    public void Dispose() => _write.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The saved Mistral key could not be decrypted. Replace it in AI settings.")]
    partial void LogKeyUnavailable();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Mistral key could not be encrypted. Check the Data Protection key ring.")]
    partial void LogKeyProtectionFailed();

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI settings not saved because the resulting Kenny options are invalid: {Errors}")]
    partial void LogInvalidConfiguration(string errors);
}
