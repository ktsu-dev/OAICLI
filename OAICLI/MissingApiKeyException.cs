// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.OAICLI;

/// <summary>
/// Thrown when no OpenAI API key is available and the console cannot prompt for one.
/// </summary>
/// <remarks>
/// A CI job or a run with redirected stdin has no terminal to type a key into. Without this the
/// prompt failed with the console library's own "non-interactive mode" error, which never says how
/// a headless run is meant to supply the key.
/// </remarks>
internal sealed class MissingApiKeyException : Exception
{
	/// <summary>
	/// Initializes a new instance of the <see cref="MissingApiKeyException"/> class.
	/// </summary>
	public MissingApiKeyException()
		: base(Auth.MissingApiKeyMessage)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="MissingApiKeyException"/> class.
	/// </summary>
	/// <param name="message">The message that describes the error.</param>
	public MissingApiKeyException(string message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="MissingApiKeyException"/> class.
	/// </summary>
	/// <param name="message">The message that describes the error.</param>
	/// <param name="innerException">The exception that caused this one.</param>
	public MissingApiKeyException(string message, Exception innerException)
		: base(message, innerException)
	{
	}
}
