// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.OAICLI.Test;

using System.Net.Http.Headers;
using ktsu.CredentialCache;
using ktsu.CredentialCache.Storage;
using ktsu.Semantics.Strings;
using Spectre.Console;
using Spectre.Console.Testing;
using CredentialCache = ktsu.CredentialCache.CredentialCache;

/// <summary>
/// Covers where the OpenAI API key lives. It is a billable bearer credential, so the contract under
/// test is that it reaches the OS secret store and does not survive in the plaintext file earlier
/// versions wrote.
/// </summary>
[TestClass]
public sealed class AuthTests
{
	private static CredentialCache NewCache() => new(new InMemoryCredentialStore());

	/// <summary>
	/// Stands in for the plaintext <c>app_data.json</c> without touching the real user profile.
	/// </summary>
	private sealed class FakeLegacyApiKeyStore(string key) : ILegacyApiKeyStore
	{
		public string Key { get; private set; } = key;

		public int ClearCount { get; private set; }

		public string Read() => Key;

		public void Clear()
		{
			Key = string.Empty;
			ClearCount++;
		}
	}

	/// <summary>
	/// A store standing in for a machine whose native secret library will not load — the Linux box
	/// with no Secret Service provider, which is the common case over SSH and in containers. By
	/// default it throws the shape the real Linux store throws: the library call sits in a static
	/// initializer, so the <see cref="DllNotFoundException"/> arrives wrapped.
	/// </summary>
	private sealed class UnavailableCredentialStore(Func<Exception>? failure = null) : ICredentialStore
	{
		private readonly Func<Exception> failure = failure ?? MissingLibsecret;

		public string Name => "Unavailable";

		public bool TryLoad(PersonaGUID persona, out Credential? credential) => throw failure();

		public void Save(PersonaGUID persona, Credential credential) => throw failure();

		public bool Remove(PersonaGUID persona) => throw failure();

		private static TypeInitializationException MissingLibsecret() =>
			new("Schema", new DllNotFoundException("libsecret-1.so.0"));
	}

	/// <summary>
	/// A key written by an earlier version is moved into the secret store rather than left where it
	/// was.
	/// </summary>
	[TestMethod]
	public void MigrateMovesALegacyKeyIntoTheSecretStore()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new("sk-legacy-key");

		bool migrated = Auth.MigrateLegacyApiKey(cache, legacy);

		Assert.IsTrue(migrated);
		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-legacy-key", stored);
	}

	/// <summary>
	/// Migration also blanks the old copy. A key that merely stops being written is still a key
	/// sitting in an unencrypted file, so this is the half of the migration that does the security
	/// work.
	/// </summary>
	[TestMethod]
	public void MigrateClearsThePlaintextCopy()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new("sk-legacy-key");

		Auth.MigrateLegacyApiKey(cache, legacy);

		Assert.AreEqual(string.Empty, legacy.Read());
		Assert.AreEqual(1, legacy.ClearCount);
	}

	/// <summary>
	/// With nothing in the legacy file there is nothing to migrate, and no pointless write to the
	/// secret store.
	/// </summary>
	[TestMethod]
	public void MigrateDoesNothingWithoutALegacyKey()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		bool migrated = Auth.MigrateLegacyApiKey(cache, legacy);

		Assert.IsFalse(migrated);
		Assert.AreEqual(0, legacy.ClearCount);
		Assert.IsFalse(Auth.TryGetApiKey(cache, out _));
	}

	/// <summary>
	/// When both copies exist the secret store wins — a stale key in the old file must not overwrite
	/// the current one — and the stale copy is still cleared.
	/// </summary>
	[TestMethod]
	public void MigrateKeepsTheStoredKeyAndStillClearsTheStaleOne()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-current-key");
		FakeLegacyApiKeyStore legacy = new("sk-stale-key");

		Auth.MigrateLegacyApiKey(cache, legacy);

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-current-key", stored);
		Assert.AreEqual(string.Empty, legacy.Read());
	}

	/// <summary>
	/// Surrounding whitespace in a hand-pasted key is not part of the key.
	/// </summary>
	[TestMethod]
	public void MigrateTrimsTheLegacyKey()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new("  sk-padded-key\n");

		Auth.MigrateLegacyApiKey(cache, legacy);

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-padded-key", stored);
	}

	/// <summary>
	/// A legacy file holding only whitespace is not a key.
	/// </summary>
	[TestMethod]
	public void MigrateTreatsAWhitespaceLegacyKeyAsAbsent()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new("   ");

		Assert.IsFalse(Auth.MigrateLegacyApiKey(cache, legacy));
		Assert.IsFalse(Auth.TryGetApiKey(cache, out _));
	}

	/// <summary>
	/// The request client takes its bearer token from the secret store.
	/// </summary>
	[TestMethod]
	public void GetClientCarriesTheStoredKeyAsABearerToken()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-stored-key");

		using HttpClient client = Auth.GetClient(cache);

		AuthenticationHeaderValue? authorization = client.DefaultRequestHeaders.Authorization;
		Assert.IsNotNull(authorization);
		Assert.AreEqual("Bearer", authorization.Scheme);
		Assert.AreEqual("sk-stored-key", authorization.Parameter);
	}

	/// <summary>
	/// A whole test class or a documented project takes minutes to generate, so the client waits
	/// longer for it than <see cref="HttpClient"/>'s default 100 seconds (#93).
	/// </summary>
	[TestMethod]
	public void GetClientWaitsLongerThanTheHttpClientDefaultForAReply()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-stored-key");

		using HttpClient client = Auth.GetClient(cache);

		Assert.AreEqual(Auth.RequestTimeout, client.Timeout);
		Assert.IsTrue(client.Timeout > TimeSpan.FromSeconds(100), $"Timeout was {client.Timeout}.");
	}

	/// <summary>
	/// A CI job supplies the key through <c>OPENAI_API_KEY</c> on a machine with no secret store. The
	/// variable is enough on its own: the client carries it, and the store, which throws on any
	/// access, is never touched, so nothing is read from or written to it.
	/// </summary>
	[TestMethod]
	public void GetClientUsesTheEnvironmentKeyWithoutTouchingTheSecretStore()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore(() => new PlatformNotSupportedException()));

		using HttpClient client = Auth.GetClient(cache, EnvironmentWith(" sk-from-env "));

		AuthenticationHeaderValue? authorization = client.DefaultRequestHeaders.Authorization;
		Assert.IsNotNull(authorization);
		Assert.AreEqual("Bearer", authorization.Scheme);
		Assert.AreEqual("sk-from-env", authorization.Parameter);
	}

	/// <summary>
	/// The environment key wins over a stored one, and is not written over it.
	/// </summary>
	[TestMethod]
	public void GetClientPrefersTheEnvironmentKeyAndDoesNotStoreIt()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-stored-key");

		using HttpClient client = Auth.GetClient(cache, EnvironmentWith("sk-from-env"));

		Assert.AreEqual("sk-from-env", client.DefaultRequestHeaders.Authorization?.Parameter);
		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-stored-key", stored);
	}

	/// <summary>
	/// A blank variable is not a key, so the stored one is used as before.
	/// </summary>
	[TestMethod]
	public void GetClientFallsBackToTheStoredKeyWhenTheVariableIsBlank()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-stored-key");

		using HttpClient client = Auth.GetClient(cache, EnvironmentWith("   "));

		Assert.AreEqual("sk-stored-key", client.DefaultRequestHeaders.Authorization?.Parameter);
	}

	/// <summary>
	/// With the variable set there is nothing to ask for and nothing to migrate: no prompt (the
	/// console gets no input, so one would fail), no secret-store access (the store throws), and
	/// the legacy file is left for a later run that does have a store.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyIsSatisfiedByTheEnvironmentKey()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore(() => new PlatformNotSupportedException()));
		FakeLegacyApiKeyStore legacy = new("sk-legacy-key");

		WithTypedInput(() => Auth.EnsureHasApiKey(cache, legacy, EnvironmentWith("sk-from-env")));

		Assert.AreEqual(0, legacy.ClearCount);
	}

	/// <summary>
	/// The no-secret-store message points at the variable, since it is the way out on such a machine.
	/// </summary>
	[TestMethod]
	public void TheNoSecretStoreMessageNamesTheEnvironmentVariable()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore());

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(cache, out _));

		Assert.Contains(Auth.ApiKeyEnvironmentVariable, exception.Message, StringComparison.Ordinal);
	}

	private static Func<string, string?> EnvironmentWith(string? apiKey) =>
		name => name == Auth.ApiKeyEnvironmentVariable ? apiKey : null;

	/// <summary>
	/// Building a client without a key is a programming error, not a request sent with an empty
	/// bearer token.
	/// </summary>
	[TestMethod]
	public void GetClientThrowsWhenNoKeyIsStored()
	{
		using CredentialCache cache = NewCache();

		Assert.ThrowsExactly<InvalidOperationException>(() => Auth.GetClient(cache));
	}

	/// <summary>
	/// The persona is a fixed constant. Regenerating it would orphan every key already in the store,
	/// so the value is pinned here rather than merely described in a comment.
	/// </summary>
	[TestMethod]
	public void PersonaIsTheFixedWellKnownIdentifier()
	{
		Assert.AreEqual(Auth.OpenAiPersonaId, Auth.OpenAiPersona.ToString());
		Assert.IsTrue(Guid.TryParse(Auth.OpenAiPersona.ToString(), out _));
	}

	/// <summary>
	/// A credential that is not a token is not a key, rather than an empty bearer token.
	/// </summary>
	[TestMethod]
	public void TryGetApiKeyIgnoresACredentialOfTheWrongShape()
	{
		using CredentialCache cache = NewCache();
		cache.AddOrReplace(Auth.OpenAiPersona, new CredentialWithNothing());

		Assert.IsFalse(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual(string.Empty, stored);
	}

	/// <summary>
	/// On a machine with no usable secret store, reading fails loudly with an explanation. The one
	/// thing it must not do is quietly fall back to a plaintext file.
	/// </summary>
	[TestMethod]
	public void ReadingWithoutASecretStoreFailsWithAnExplanation()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore());

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(cache, out _));

		Assert.Contains("secret store", exception.Message, StringComparison.Ordinal);
		Assert.IsInstanceOfType<TypeInitializationException>(exception.InnerException);
	}

	/// <summary>
	/// The unwrapped shapes still count, so a store that throws the native failure directly is
	/// recognised as well as one that throws it from a static initializer.
	/// </summary>
	[TestMethod]
	public void ReadingWithoutASecretStoreFailsWithAnExplanationForAnUnwrappedFailure()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore(() => new DllNotFoundException("libsecret-1.so.0")));

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(cache, out _));

		Assert.IsInstanceOfType<DllNotFoundException>(exception.InnerException);
	}

	/// <summary>
	/// Only a missing native library is looked through. A static initializer failing for some other
	/// reason is a real fault, not a missing secret store, and must not be reported as one.
	/// </summary>
	[TestMethod]
	public void IsMissingSecretStoreLooksThroughTypeInitializationOnlyForAMissingLibrary()
	{
		Assert.IsTrue(Auth.IsMissingSecretStore(new TypeInitializationException("Schema", new DllNotFoundException())));
		Assert.IsTrue(Auth.IsMissingSecretStore(new TypeInitializationException("Outer", new TypeInitializationException("Schema", new EntryPointNotFoundException()))));
		Assert.IsTrue(Auth.IsMissingSecretStore(new PlatformNotSupportedException()));
		Assert.IsFalse(Auth.IsMissingSecretStore(new TypeInitializationException("Schema", new InvalidOperationException())));
		Assert.IsFalse(Auth.IsMissingSecretStore(new TypeInitializationException("Schema", null)));
		Assert.IsFalse(Auth.IsMissingSecretStore(new InvalidOperationException()));
		Assert.IsTrue(Auth.IsMissingSecretStore(new CredentialStoreException("lookup failed")));
		Assert.IsTrue(Auth.IsMissingSecretStore(new CredentialStoreException("load failed", new DllNotFoundException())));
	}

	/// <summary>
	/// Current CredentialCache wraps a missing libsecret in a <see cref="CredentialStoreException"/>
	/// rather than a <see cref="TypeInitializationException"/>, so that wrapper is looked through too.
	/// </summary>
	[TestMethod]
	public void ReadingWithoutASecretStoreRecognisesAMissingLibraryWrappedByTheStore()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore(
			() => new CredentialStoreException("libsecret could not be loaded", new DllNotFoundException("libsecret-1.so.0"))));

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(cache, out _));

		Assert.Contains(Auth.ApiKeyEnvironmentVariable, exception.Message, StringComparison.Ordinal);
		Assert.IsInstanceOfType<CredentialStoreException>(exception.InnerException);
	}

	/// <summary>
	/// libsecret installed with no Secret Service or D-Bus session running, the usual state over SSH,
	/// in a container or on a CI runner, makes the store's own lookup fail. That is a machine with no
	/// usable secret store, and the store's detail is kept in the message.
	/// </summary>
	[TestMethod]
	public void ReadingWhenTheStoresLookupFailsNamesTheEnvironmentVariableAndKeepsTheDetail()
	{
		const string Detail = "secret_password_lookup_sync failed: Cannot autolaunch D-Bus without X11 $DISPLAY";
		using CredentialCache cache = new(new UnavailableCredentialStore(() => new CredentialStoreException(Detail)));

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(cache, out _));

		Assert.Contains(Auth.ApiKeyEnvironmentVariable, exception.Message, StringComparison.Ordinal);
		Assert.Contains(Detail, exception.Message, StringComparison.Ordinal);
		Assert.IsInstanceOfType<CredentialStoreException>(exception.InnerException);
	}

	/// <summary>
	/// A failure already reported as a missing secret store is passed on as it is, not wrapped again.
	/// </summary>
	[TestMethod]
	public void AFailureAlreadyReportedAsNoSecretStoreIsNotWrappedAgain()
	{
		using CredentialCache unavailable = new(new UnavailableCredentialStore());
		CredentialStoreException reported =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(unavailable, out _));

		using CredentialCache cache = new(new UnavailableCredentialStore(() => reported));

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.TryGetApiKey(cache, out _));

		Assert.AreSame(reported, exception);
	}

	/// <summary>
	/// The same holds for writing: no store means no key is saved anywhere.
	/// </summary>
	[TestMethod]
	public void WritingWithoutASecretStoreFailsWithAnExplanation()
	{
		using CredentialCache cache = new(new UnavailableCredentialStore());

		CredentialStoreException exception =
			Assert.ThrowsExactly<CredentialStoreException>(() => Auth.StoreApiKey(cache, "sk-key"));

		Assert.Contains("secret store", exception.Message, StringComparison.Ordinal);
	}

	/// <summary>
	/// Storing replaces whatever was there, so re-entering a key after rotating it takes effect.
	/// </summary>
	[TestMethod]
	public void StoreApiKeyReplacesAnExistingKey()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-first");
		Auth.StoreApiKey(cache, "sk-second");

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-second", stored);
	}

	/// <summary>
	/// A blank key is rejected at the point of storage rather than written and read back as nothing.
	/// </summary>
	[TestMethod]
	public void StoreApiKeyRejectsABlankKey()
	{
		using CredentialCache cache = NewCache();

		Assert.ThrowsExactly<ArgumentException>(() => Auth.StoreApiKey(cache, "   "));
	}

	/// <summary>
	/// With a key already in the store there is nothing to prompt for, so this completes without a
	/// console at all — which is what lets the migration path run unattended.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyIsSatisfiedByTheMigratedKey()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new("sk-legacy-key");

		Auth.EnsureHasApiKey(cache, legacy);

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-legacy-key", stored);
		Assert.AreEqual(string.Empty, legacy.Read());
	}

	/// <summary>
	/// The persona is built through the same semantic-string factory the cache keys on, so a token
	/// stored under it round-trips.
	/// </summary>
	[TestMethod]
	public void StoredCredentialIsATokenUnderTheOpenAiPersona()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-stored-key");

		Assert.IsTrue(cache.TryGet(SemanticString<PersonaGUID>.Create(Auth.OpenAiPersonaId), out Credential? credential));
		Assert.IsInstanceOfType<CredentialWithToken>(credential);
		Assert.AreEqual("sk-stored-key", ((CredentialWithToken)credential!).Token.ToString());
	}

	/// <summary>
	/// Runs <paramref name="body"/> against a console that replays <paramref name="entries"/> as if
	/// they had been typed.
	/// </summary>
	private static void WithTypedInput(Action body, params string[] entries) => _ = OutputOfTypedInput(body, entries);

	/// <inheritdoc cref="WithTypedInput"/>
	/// <returns>Everything written to the console while <paramref name="body"/> ran.</returns>
	private static string OutputOfTypedInput(Action body, params string[] entries)
	{
		IAnsiConsole original = AnsiConsole.Console;
		try
		{
			TestConsole console = new();
			_ = console.Interactive();
			foreach (string entry in entries)
			{
				console.Input.PushTextWithEnter(entry);
			}

			AnsiConsole.Console = console;
			body();
			return console.Output;
		}
		finally
		{
			AnsiConsole.Console = original;
		}
	}

	/// <summary>
	/// The key is a billable bearer credential, so typing it must not echo it to the terminal where
	/// it would sit in scrollback, screen shares and recordings.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyDoesNotEchoTheKeyAsItIsTyped()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		string output = OutputOfTypedInput(() => Auth.EnsureHasApiKey(cache, legacy), "sk-secret-XYZ");

		Assert.DoesNotContain("sk-secret-XYZ", output);
		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-secret-XYZ", stored);
	}

	/// <summary>
	/// With no key anywhere, the user is asked for one and it goes to the secret store.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyStoresTheKeyTheUserTypes()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		WithTypedInput(() => Auth.EnsureHasApiKey(cache, legacy), "sk-typed-key");

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-typed-key", stored);
	}

	/// <summary>
	/// A blank answer is not a key, so the prompt comes back rather than storing an empty token and
	/// moving on. The second entry is only reached if the first was rejected.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyKeepsAskingUntilAKeyIsGiven()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		WithTypedInput(() => Auth.EnsureHasApiKey(cache, legacy), "   ", "sk-second-try");

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-second-try", stored);
	}

	/// <summary>
	/// A key already in the store means no prompt at all — the console is given no input, so any
	/// prompt would fail rather than quietly succeed.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyDoesNotPromptWhenAKeyIsStored()
	{
		using CredentialCache cache = NewCache();
		Auth.StoreApiKey(cache, "sk-already-there");
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		WithTypedInput(() => Auth.EnsureHasApiKey(cache, legacy));

		Assert.IsTrue(Auth.TryGetApiKey(cache, out string stored));
		Assert.AreEqual("sk-already-there", stored);
	}

	/// <summary>
	/// The real legacy store reads the field earlier versions wrote, and clearing it blanks the
	/// persisted copy rather than only the in-memory one.
	/// </summary>
	[TestMethod]
	public void AppDataLegacyStoreReadsAndClearsThePersistedField()
	{
		AppDataLegacyApiKeyStore legacy = new();
		AppData appData = AppData.Get();
		appData.ApiKey = "sk-on-disk";
		appData.Save();

		try
		{
			Assert.AreEqual("sk-on-disk", legacy.Read());

			legacy.Clear();

			Assert.AreEqual(string.Empty, legacy.Read());
			Assert.AreEqual(string.Empty, AppData.Get().ApiKey);
		}
		finally
		{
			AppData.Get().ApiKey = string.Empty;
			AppData.Get().Save();
		}
	}

	/// <summary>
	/// Clearing an already-empty field does not write the file again.
	/// </summary>
	[TestMethod]
	public void AppDataLegacyStoreClearIsANoOpWhenEmpty()
	{
		AppDataLegacyApiKeyStore legacy = new();
		AppData.Get().ApiKey = string.Empty;

		legacy.Clear();

		Assert.AreEqual(string.Empty, legacy.Read());
	}

	/// <summary>
	/// With no key anywhere and a console that cannot prompt (CI, piped or redirected stdin), the
	/// run must say how to supply a key rather than fail with the console library's own
	/// "non-interactive mode" error, which never mentions <see cref="Auth.ApiKeyEnvironmentVariable"/>.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyNamesTheEnvironmentVariableWhenTheConsoleCannotPrompt()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		IAnsiConsole original = AnsiConsole.Console;
		try
		{
			using TestConsole console = new();
			AnsiConsole.Console = console;

			MissingApiKeyException exception =
				Assert.ThrowsExactly<MissingApiKeyException>(() => Auth.EnsureHasApiKey(cache, legacy));

			Assert.Contains(Auth.ApiKeyEnvironmentVariable, exception.Message);
		}
		finally
		{
			AnsiConsole.Console = original;
		}

		Assert.IsFalse(Auth.TryGetApiKey(cache, out _));
	}

	/// <summary>
	/// A key in the environment still satisfies a non-interactive run on its own.
	/// </summary>
	[TestMethod]
	public void EnsureHasApiKeyAcceptsTheEnvironmentVariableWhenTheConsoleCannotPrompt()
	{
		using CredentialCache cache = NewCache();
		FakeLegacyApiKeyStore legacy = new(string.Empty);

		IAnsiConsole original = AnsiConsole.Console;
		try
		{
			using TestConsole console = new();
			AnsiConsole.Console = console;

			Auth.EnsureHasApiKey(cache, legacy, name => name == Auth.ApiKeyEnvironmentVariable ? "sk-env-key" : null);
		}
		finally
		{
			AnsiConsole.Console = original;
		}

		// Satisfied by the environment alone: nothing was prompted for or written to the store.
		Assert.IsFalse(Auth.TryGetApiKey(cache, out _));
	}

	/// <summary>
	/// The parameterless form carries the same guidance as the one <see cref="Auth"/> throws, and the
	/// remaining standard constructor keeps its message and cause.
	/// </summary>
	[TestMethod]
	public void MissingApiKeyExceptionConstructorsCarryTheirMessageAndCause()
	{
		Assert.AreEqual(Auth.MissingApiKeyMessage, new MissingApiKeyException().Message);

		InvalidOperationException cause = new("prompt failed");
		MissingApiKeyException wrapped = new("no key", cause);

		Assert.AreEqual("no key", wrapped.Message);
		Assert.AreSame(cause, wrapped.InnerException);
	}
}
