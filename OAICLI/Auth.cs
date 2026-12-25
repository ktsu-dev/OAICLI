// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.OAICLI;

using ktsu.CredentialCache;
using ktsu.CredentialCache.Storage;
using ktsu.Semantics.Strings;
using Spectre.Console;
using CredentialCache = ktsu.CredentialCache.CredentialCache;

/// <summary>
/// Owns the OpenAI API key: where it is kept, how it is asked for, and how it reaches a request.
/// </summary>
/// <remarks>
/// The key is a billable bearer credential, so it lives in the operating system's secret store
/// (Windows Credential Manager, macOS Keychain, libsecret on Linux) by way of
/// <see cref="CredentialCache"/> — not in the plaintext JSON file earlier versions used.
/// </remarks>
internal static class Auth
{
	/// <summary>
	/// The fixed, well-known persona under which OAICLI's single credential is stored.
	/// </summary>
	/// <remarks>
	/// <see cref="CredentialCache"/> keys every secret by <see cref="PersonaGUID"/> because it is
	/// built for the multi-persona case. OAICLI only ever holds one secret, so this is a constant
	/// rather than something generated per install — changing it would orphan every key already in
	/// the store.
	/// </remarks>
	internal const string OpenAiPersonaId = "e3b7a1d4-9c52-4f18-8a6b-0d5f2c7e41ab";

	/// <summary>
	/// Scopes OAICLI's entries within the OS secret store so they cannot collide with another ktsu
	/// tool's credentials on a shared host.
	/// </summary>
	internal const string CredentialServiceName = "ktsu.OAICLI";

	/// <summary>
	/// The environment variable that supplies the key for CI and other headless runs.
	/// </summary>
	/// <remarks>
	/// It takes precedence over the secret store and is never written back to it, so a pipeline
	/// secret stays a pipeline secret and a machine with no secret store or no TTY can still run.
	/// </remarks>
	internal const string ApiKeyEnvironmentVariable = "OPENAI_API_KEY";

	private const string NoSecretStoreMessage =
		"OAICLI keeps your OpenAI API key in the operating system's secret store, and this machine has none available. " +
		"On Linux that usually means no Secret Service provider (libsecret with GNOME Keyring or KWallet) is installed and " +
		"unlocked, which is common over SSH and in containers. Install and unlock one, then run OAICLI again, " +
		"or set the " + ApiKeyEnvironmentVariable + " environment variable for this run (it is used as-is and never stored). " +
		"OAICLI will not fall back to writing the key to a plain file.";

	/// <summary>
	/// What a run with no key, and no console to prompt on, is told.
	/// </summary>
	internal const string MissingApiKeyMessage =
		"No OpenAI API key is available, and this console cannot prompt for one because its input is not interactive " +
		"(a CI job, or piped or redirected stdin). Set the " + ApiKeyEnvironmentVariable + " environment variable for this run " +
		"(it is used as-is and never stored), or run OAICLI once in a terminal to save a key to the secret store.";

	private static readonly Lazy<CredentialCache> LazyDefaultCache =
		new(() => new CredentialCache(CreateDefaultStore()));

	/// <summary>
	/// Gets the persona built from <see cref="OpenAiPersonaId"/>.
	/// </summary>
	internal static PersonaGUID OpenAiPersona { get; } = SemanticString<PersonaGUID>.Create(OpenAiPersonaId);

	/// <summary>
	/// Gets the cache backed by this machine's secret store.
	/// </summary>
	/// <remarks>
	/// Built directly rather than taken from <see cref="CredentialCache.Instance"/> so the store
	/// carries OAICLI's own service name; the singleton can only ever use the library default.
	/// Constructed lazily so a machine with no secret store fails when a key is actually needed,
	/// rather than at class load.
	/// </remarks>
	internal static CredentialCache DefaultCache => LazyDefaultCache.Value;

	/// <summary>
	/// Ensures an API key is available. A key in <see cref="ApiKeyEnvironmentVariable"/> satisfies
	/// this on its own, without touching the secret store. Otherwise a key left in the legacy
	/// plaintext file is migrated, and the user is prompted when there is still none.
	/// </summary>
	/// <exception cref="MissingApiKeyException">There is still no key and the console cannot prompt.</exception>
	internal static void EnsureHasApiKey() =>
		EnsureHasApiKey(() => DefaultCache, new AppDataLegacyApiKeyStore(), Environment.GetEnvironmentVariable);

	/// <inheritdoc cref="EnsureHasApiKey()"/>
	internal static void EnsureHasApiKey(CredentialCache cache, ILegacyApiKeyStore legacy) =>
		EnsureHasApiKey(cache, legacy, _ => null);

	/// <inheritdoc cref="EnsureHasApiKey()"/>
	/// <param name="cache">The secret store the key is kept in.</param>
	/// <param name="legacy">The plaintext file earlier versions wrote.</param>
	/// <param name="getEnvironmentVariable">Reads an environment variable by name.</param>
	internal static void EnsureHasApiKey(CredentialCache cache, ILegacyApiKeyStore legacy, Func<string, string?> getEnvironmentVariable)
	{
		Ensure.NotNull(cache);
		EnsureHasApiKey(() => cache, legacy, getEnvironmentVariable);
	}

	private static void EnsureHasApiKey(Func<CredentialCache> getCache, ILegacyApiKeyStore legacy, Func<string, string?> getEnvironmentVariable)
	{
		if (TryGetEnvironmentApiKey(getEnvironmentVariable, out _))
		{
			return;
		}

		CredentialCache cache = getCache();
		MigrateLegacyApiKey(cache, legacy);

		while (!TryGetApiKey(cache, out _))
		{
			if (!AnsiConsole.Profile.Capabilities.Interactive)
			{
				throw new MissingApiKeyException(MissingApiKeyMessage);
			}

			TextPrompt<string> textPrompt = new TextPrompt<string>("Supply your OpenAI api key:").Secret();
			string entered = AnsiConsole.Prompt(textPrompt).Trim();
			if (entered.Length > 0)
			{
				StoreApiKey(cache, entered);
			}
		}
	}

	/// <summary>
	/// Moves a key left behind in the legacy plaintext file into the secret store, then blanks it
	/// there.
	/// </summary>
	/// <returns><see langword="true"/> when a legacy key was found, <see langword="false"/> otherwise.</returns>
	/// <remarks>
	/// The key is written to the secret store before the old copy is cleared, so a store that throws
	/// cannot lose it. Clearing matters as much as migrating: a key that merely stops being written
	/// is still a key sitting in the old file.
	/// </remarks>
	internal static bool MigrateLegacyApiKey(CredentialCache cache, ILegacyApiKeyStore legacy)
	{
		Ensure.NotNull(cache);
		Ensure.NotNull(legacy);

		string legacyKey = legacy.Read().Trim();
		if (legacyKey.Length == 0)
		{
			return false;
		}

		if (!TryGetApiKey(cache, out _))
		{
			StoreApiKey(cache, legacyKey);
		}

		legacy.Clear();
		return true;
	}

	/// <summary>
	/// Reads the key supplied through <see cref="ApiKeyEnvironmentVariable"/>.
	/// </summary>
	/// <returns><see langword="true"/> when the variable holds a non-blank key.</returns>
	internal static bool TryGetEnvironmentApiKey(Func<string, string?> getEnvironmentVariable, out string apiKey)
	{
		Ensure.NotNull(getEnvironmentVariable);

		apiKey = getEnvironmentVariable(ApiKeyEnvironmentVariable)?.Trim() ?? string.Empty;
		return apiKey.Length > 0;
	}

	/// <summary>
	/// Reads the stored API key.
	/// </summary>
	/// <returns><see langword="true"/> when a non-empty key was found.</returns>
	/// <exception cref="CredentialStoreException">This machine has no usable secret store.</exception>
	internal static bool TryGetApiKey(CredentialCache cache, out string apiKey)
	{
		Ensure.NotNull(cache);

		Credential? credential;
		try
		{
			if (!cache.TryGet(OpenAiPersona, out credential))
			{
				apiKey = string.Empty;
				return false;
			}
		}
		catch (Exception ex) when (IsMissingSecretStore(ex) && !IsReportedAsNoSecretStore(ex))
		{
			throw NoSecretStore(ex);
		}

		apiKey = credential is CredentialWithToken token ? token.Token.ToString() : string.Empty;
		return apiKey.Length > 0;
	}

	/// <summary>
	/// Writes the API key to the secret store, replacing any key already there.
	/// </summary>
	/// <exception cref="CredentialStoreException">This machine has no usable secret store.</exception>
	internal static void StoreApiKey(CredentialCache cache, string apiKey)
	{
		Ensure.NotNull(cache);
		Ensure.NotNullOrWhiteSpace(apiKey);

		CredentialWithToken credential = new() { Token = SemanticString<CredentialToken>.Create(apiKey) };

		try
		{
			cache.AddOrReplace(OpenAiPersona, credential);
		}
		catch (Exception ex) when (IsMissingSecretStore(ex) && !IsReportedAsNoSecretStore(ex))
		{
			throw NoSecretStore(ex);
		}
	}

	/// <summary>
	/// How long a request waits for the API's reply before giving up.
	/// </summary>
	/// <remarks>
	/// A request is one non-streaming call whose reply can be a whole test class or every documented
	/// file in a project, up to the model's output limit. That takes minutes to generate, far past
	/// <see cref="HttpClient"/>'s default of 100 seconds, and a client that gives up first still pays
	/// for the reply it throws away.
	/// </remarks>
	internal static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(10);

	/// <summary>
	/// Builds an <see cref="HttpClient"/> carrying the key as a bearer token: the one in
	/// <see cref="ApiKeyEnvironmentVariable"/> when it is set, otherwise the stored one.
	/// </summary>
	internal static HttpClient GetClient() => GetClient(() => DefaultCache, Environment.GetEnvironmentVariable);

	/// <inheritdoc cref="GetClient()"/>
	internal static HttpClient GetClient(CredentialCache cache) => GetClient(cache, _ => null);

	/// <inheritdoc cref="GetClient()"/>
	/// <param name="cache">The secret store the key is kept in.</param>
	/// <param name="getEnvironmentVariable">Reads an environment variable by name.</param>
	internal static HttpClient GetClient(CredentialCache cache, Func<string, string?> getEnvironmentVariable)
	{
		Ensure.NotNull(cache);
		return GetClient(() => cache, getEnvironmentVariable);
	}

	private static HttpClient GetClient(Func<CredentialCache> getCache, Func<string, string?> getEnvironmentVariable)
	{
		if (!TryGetEnvironmentApiKey(getEnvironmentVariable, out string apiKey) && !TryGetApiKey(getCache(), out apiKey))
		{
			throw new InvalidOperationException(
				$"No OpenAI API key is stored. Call {nameof(EnsureHasApiKey)} before building a client.");
		}

		HttpClient client = new() { Timeout = RequestTimeout };
		client.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");
		return client;
	}

	private static ICredentialStore CreateDefaultStore()
	{
		try
		{
			return CredentialStoreFactory.CreateDefault(CredentialServiceName);
		}
		catch (Exception ex) when (IsMissingSecretStore(ex) && !IsReportedAsNoSecretStore(ex))
		{
			throw NoSecretStore(ex);
		}
	}

	/// <summary>
	/// Recognises the ways a machine without a secret store makes itself known: the factory refusing
	/// the platform outright, the native library failing to resolve on first use, or the store failing
	/// its own lookup. A library call made from a static initializer surfaces wrapped in a
	/// <see cref="TypeInitializationException"/>, which is how older CredentialCache versions report a
	/// missing libsecret, so the wrapper is looked through.
	/// </summary>
	/// <remarks>
	/// The Linux store throws <see cref="CredentialStoreException"/> for every libsecret or D-Bus failure,
	/// most often libsecret installed with no Secret Service or D-Bus session running, as over SSH, in a
	/// container or on a CI runner. That machine has no usable secret store either, and the way out is
	/// the same <see cref="ApiKeyEnvironmentVariable"/>. Newer CredentialCache versions also report a
	/// missing libsecret that way, as a <see cref="CredentialStoreException"/> around the
	/// <see cref="DllNotFoundException"/>.
	/// </remarks>
	internal static bool IsMissingSecretStore(Exception exception) =>
		exception is TypeInitializationException { InnerException: { } inner }
			? IsMissingSecretStore(inner)
			: exception is PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException or CredentialStoreException;

	/// <summary>
	/// Whether <paramref name="exception"/> is already the explanation <see cref="NoSecretStore"/> gives,
	/// which is passed on as it is rather than wrapped in a second copy of itself.
	/// </summary>
	private static bool IsReportedAsNoSecretStore(Exception exception) =>
		exception is CredentialStoreException && exception.Message.StartsWith(NoSecretStoreMessage, StringComparison.Ordinal);

	/// <summary>
	/// Explains that this machine has no usable secret store, adding what the store itself reported, so
	/// a failure such as "Cannot autolaunch D-Bus without X11 $DISPLAY" is still shown.
	/// </summary>
	private static CredentialStoreException NoSecretStore(Exception exception)
	{
		Exception innermost = exception;
		while (innermost.InnerException is { } inner)
		{
			innermost = inner;
		}

		string detail = innermost.Message.Trim();
		string message = detail.Length == 0
			? NoSecretStoreMessage
			: $"{NoSecretStoreMessage} The secret store reported: {detail}";

		return new CredentialStoreException(message, exception);
	}
}
