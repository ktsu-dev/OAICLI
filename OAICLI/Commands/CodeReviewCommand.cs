// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.OAICLI;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ktsu.CredentialCache.Storage;
using ktsu.Extensions;
using Spectre.Console;
using Spectre.Console.Cli;

internal abstract partial class CodeReviewCommand : Command<CodeReviewCommand.Settings>
{
	internal abstract Request TaskRequest { get; }

	internal virtual void Setup(Settings settings) { }

	/// <summary>
	/// The command's settings.
	/// </summary>
	/// <remarks>
	/// Deliberately empty. A file path argument, <c>--context</c> and <c>--force</c> were declared
	/// here, but nothing read them: every command sent the same files whatever was passed and exited
	/// zero, so a user had no way to tell their input was dropped. Without them, the parser rejects
	/// those inputs with an error and a non-zero exit code. They come back when something consumes
	/// them, which for <c>--force</c> means reviving the commented-out apply path below.
	/// </remarks>
	public sealed class Settings : CommandSettings;

	/// <summary>
	/// The exit code reported when the API request did not succeed, so a script gating on this tool
	/// can tell a failed review from a completed one.
	/// </summary>
	internal const int RequestFailedExitCode = 1;

	protected override int Execute([NotNull] CommandContext context, [NotNull] Settings settings, CancellationToken cancellationToken) =>
		Run(TaskRequest.Send, () => Setup(settings));

	//string responseJson = OAICLI.MakeRequest(TaskRequest);
	//var jsonNode = JsonNode.Parse(responseJson);
	//var responseObj = jsonNode as JsonObject;
	//var choicesArray = responseObj?["choices"] as JsonArray;
	//var choiceObj = choicesArray?[0] as JsonObject;
	//var messageObj = choiceObj?["message"] as JsonObject;
	//string contentModified = messageObj?["content"]?.ToString() ?? "";

	//if (!string.IsNullOrWhiteSpace(contentModified))
	//{
	//	string fileDir = Path.GetDirectoryName(settings.FilePath) ?? string.Empty;
	//	if (string.IsNullOrWhiteSpace(fileDir))
	//	{
	//		throw new InvalidOperationException($"Invalid file path: {settings.FilePath}");
	//	}

	//	if (!Directory.Exists(fileDir))
	//	{
	//		throw new DirectoryNotFoundException($"Directory not found: {fileDir}");
	//	}

	//	string tmpFilePath = Path.Combine(fileDir, Path.GetFileNameWithoutExtension(settings.FilePath) + ".tmp" + Path.GetExtension(settings.FilePath));
	//	File.WriteAllText(tmpFilePath, contentModified);

	//	if (!string.IsNullOrWhiteSpace(aiResponse))
	//	{
	//		Console.WriteLine(aiResponse);
	//	}

	//	if (!settings.Force)
	//	{
	//		_ = Process.Start(new ProcessStartInfo()
	//		{
	//			FileName = "code",
	//			Arguments = $"--diff {settings.FilePath} {tmpFilePath}",
	//			UseShellExecute = true,
	//		});
	//	}

	//	bool takeChange = settings.Force;
	//	if (!takeChange)
	//	{
	//		var textPrompt = new ConfirmationPrompt("Take the change?");
	//		takeChange = AnsiConsole.Prompt(textPrompt);
	//		Console.WriteLine(takeChange ? "Confirmed" : "Declined");
	//	}

	//	if (takeChange)
	//	{
	//		File.Delete(settings.FilePath);
	//		File.Move(tmpFilePath, settings.FilePath);
	//	}
	//	else
	//	{
	//		File.Delete(tmpFilePath);
	//	}
	//}

	/// <summary>
	/// Sends the request, and changes the user's files only once it has succeeded.
	/// </summary>
	/// <remarks>
	/// A run that never got an answer -- no key, a rejection, a timeout -- has nothing to apply, so it
	/// must leave the solution as it found it. Scaffolding ahead of the request left a project behind
	/// on every failed run, and the user's build broke until they removed it by hand.
	/// </remarks>
	/// <param name="sendRequest">Sends the request and returns the body of the response.</param>
	/// <param name="applyResult">Writes the command's changes, called only after a successful request.</param>
	/// <returns>The exit code from <see cref="SendRequest"/>.</returns>
	internal static int Run([NotNull] Func<string> sendRequest, [NotNull] Action applyResult)
	{
		Ensure.NotNull(applyResult);

		int exitCode = SendRequest(sendRequest);
		if (exitCode == 0)
		{
			applyResult();
		}

		return exitCode;
	}

	/// <summary>
	/// Runs the request and turns its outcome into an exit code.
	/// </summary>
	/// <remarks>
	/// Returning zero regardless of what came back makes a rejected request — an expired key, a rate
	/// limit, an unreachable endpoint — look to the caller exactly like a completed one, so the
	/// failure has to reach the exit code and the console rather than being printed as a result.
	/// </remarks>
	/// <param name="sendRequest">Sends the request and returns the body of the response.</param>
	/// <returns>Zero when the request succeeded, <see cref="RequestFailedExitCode"/> when it did not.</returns>
	internal static int SendRequest([NotNull] Func<string> sendRequest)
	{
		Ensure.NotNull(sendRequest);

		try
		{
			_ = sendRequest();
			return 0;
		}
		catch (HttpRequestException ex)
		{
			return ReportFailure(Describe(ex));
		}
		catch (AggregateException ex) when (ex.InnerException is HttpRequestException or TaskCanceledException)
		{
			return ReportFailure(Describe(ex.InnerException));
		}
		catch (TaskCanceledException ex)
		{
			return ReportFailure(Describe(ex));
		}
		catch (MissingApiKeyException ex)
		{
			return ReportFailure(ex.Message);
		}
		catch (CredentialStoreException ex)
		{
			// No usable secret store, already explained in terms of OPENAI_API_KEY by Auth
			return ReportFailure(ex.Message);
		}
	}

	/// <summary>
	/// Puts a failure into the terms the person running the command needs.
	/// </summary>
	/// <remarks>
	/// A request the API rejected already carries its status and error body in the message. One that
	/// never reached the API has no status, and saying so is the difference between "your key is
	/// wrong" and "your network is down".
	/// </remarks>
	/// <param name="ex">The failure to describe, which <see cref="SendRequest"/> has already narrowed
	/// to a rejection, a send that did not happen, or a timeout.</param>
	/// <returns>The message to report.</returns>
	internal static string Describe(Exception ex) => ex switch
	{
		HttpRequestException { StatusCode: not null } rejected => rejected.Message,
		HttpRequestException unsent => $"The OpenAI API request could not be sent: {unsent.Message}",

		// Everything else SendRequest catches is a timeout; it does not reach here by any other route.
		_ => $"The OpenAI API request timed out after {Auth.RequestTimeout.TotalMinutes:0} minutes without a reply: {ex.Message}",
	};

	/// <summary>
	/// Writes the failure to the console and hands back the exit code that goes with it.
	/// </summary>
	/// <param name="message">The failure to report.</param>
	/// <returns><see cref="RequestFailedExitCode"/>.</returns>
	private static int ReportFailure(string message)
	{
		AnsiConsole.MarkupLineInterpolated($"[red]{message}[/]");
		return RequestFailedExitCode;
	}

	internal static string EnsureTrainingNewLine(string contentOriginal, string contentModified)
	{
		LineEndingStyle lineEndingsOriginal = contentOriginal.DetermineLineEndings();
		contentModified = contentModified.NormalizeLineEndings(LineEndingStyle.Unix);
		contentModified = contentModified.Trim();
		contentModified += "\n";

		contentModified = contentModified.NormalizeLineEndings(lineEndingsOriginal);
		return contentModified;
	}

	/// <summary>
	/// Adds one project entry to a solution's project list, immediately before the first global
	/// section.
	/// </summary>
	/// <remarks>
	/// Anchored on the <c>Global</c> line rather than on an <c>EndProject</c> one. Replacing
	/// "EndProject" rewrote every occurrence of it: each existing project gained a copy of the new
	/// entry, all sharing one GUID, and lost its own terminator to the replacement -- so no solution
	/// with more than one project survived. "EndProject" is also a prefix of "EndProjectSection", so
	/// a solution carrying solution folders or nested-project sections had those mangled too.
	/// <para>
	/// The entry is passed in with Unix newlines and converted to whatever the solution already uses,
	/// so editing a file does not leave it with two conventions in it.
	/// </para>
	/// </remarks>
	/// <param name="solutionContent">The solution file's current content.</param>
	/// <param name="projectEntry">
	/// The <c>Project(...)</c> through <c>EndProject</c> block to add, with Unix newlines and no
	/// trailing one.
	/// </param>
	/// <returns>The solution content with the entry added once.</returns>
	internal static string InsertProjectEntry(string solutionContent, string projectEntry)
	{
		LineEndingStyle lineEndings = solutionContent.DetermineLineEndings();
		string block = $"{projectEntry}\n".NormalizeLineEndings(lineEndings);

		// The project list ends where the first global section begins. GlobalSection lines are nested
		// inside that section, so the first line starting with "Global" is always the section header.
		int globalIndex = solutionContent.IndexOf("\nGlobal", StringComparison.Ordinal);
		if (globalIndex < 0)
		{
			// No global section to sit in front of, so the entry goes last, on a line of its own.
			string separator = solutionContent.EndsWith('\n') ? string.Empty : "\n".NormalizeLineEndings(lineEndings);
			return string.Concat(solutionContent, separator, block);
		}

		return solutionContent.Insert(globalIndex + 1, block);
	}

	/// <summary>
	/// Maps a project onto every configuration the solution declares.
	/// </summary>
	/// <remarks>
	/// A project with no <c>ProjectConfigurationPlatforms</c> lines is listed by the solution but
	/// never built by it, so <c>dotnet build</c> and <c>dotnet test</c> on the solution skip it
	/// without a word. Each solution configuration is mapped to the same configuration on
	/// <c>Any CPU</c>, which is what <c>dotnet sln add</c> writes for an SDK-style project.
	/// </remarks>
	/// <param name="solutionContent">The solution file's current content.</param>
	/// <param name="projectGuid">The project's GUID, braces included.</param>
	/// <returns>
	/// The solution content with the project's configuration lines added, or unchanged when the
	/// solution declares no configurations.
	/// </returns>
	internal static string AddProjectConfigurations(string solutionContent, string projectGuid)
	{
		const string solutionConfigurationsHeader = "GlobalSection(SolutionConfigurationPlatforms) = preSolution";
		const string projectConfigurationsHeader = "GlobalSection(ProjectConfigurationPlatforms) = postSolution";
		const string sectionEnd = "EndGlobalSection";

		LineEndingStyle lineEndings = solutionContent.DetermineLineEndings();
		List<string> lines = [.. solutionContent.Split('\n').Select(line => line.TrimEnd('\r'))];

		int solutionConfigurationsStart = lines.FindIndex(line => line.Trim() == solutionConfigurationsHeader);
		if (solutionConfigurationsStart < 0)
		{
			return solutionContent;
		}

		int solutionConfigurationsEnd = lines.FindIndex(solutionConfigurationsStart, line => line.Trim() == sectionEnd);
		if (solutionConfigurationsEnd < 0)
		{
			return solutionContent;
		}

		List<string> configurations = [.. lines
			.Skip(solutionConfigurationsStart + 1)
			.Take(solutionConfigurationsEnd - solutionConfigurationsStart - 1)
			.Select(line => line.Split('=')[0].Trim())
			.Where(configuration => configuration.Length > 0)];
		if (configurations.Count == 0)
		{
			return solutionContent;
		}

		List<string> mappings = [];
		foreach (string configuration in configurations)
		{
			string projectConfiguration = $"{configuration.Split('|')[0]}|Any CPU";
			mappings.Add($"\t\t{projectGuid}.{configuration}.ActiveCfg = {projectConfiguration}");
			mappings.Add($"\t\t{projectGuid}.{configuration}.Build.0 = {projectConfiguration}");
		}

		int projectConfigurationsStart = lines.FindIndex(line => line.Trim() == projectConfigurationsHeader);
		if (projectConfigurationsStart < 0)
		{
			// No project has been mapped yet, so the section itself goes in after the solution's own.
			lines.InsertRange(solutionConfigurationsEnd + 1, [$"\t{projectConfigurationsHeader}", .. mappings, $"\t{sectionEnd}"]);
		}
		else
		{
			int projectConfigurationsEnd = lines.FindIndex(projectConfigurationsStart, line => line.Trim() == sectionEnd);
			lines.InsertRange(projectConfigurationsEnd, mappings);
		}

		return string.Join("\n", lines).NormalizeLineEndings(lineEndings);
	}

	/// <summary>
	/// Names a file the way a request sends it: relative to <paramref name="baseDirectory"/>, with
	/// <c>/</c> separators, so the user's home directory layout never reaches the model and the request
	/// is the same on every OS (#109).
	/// </summary>
	/// <param name="baseDirectory">The solution or project directory the request is about.</param>
	/// <param name="filePath">The file's full path.</param>
	/// <returns>The path to send.</returns>
	internal static string RequestPath(string baseDirectory, string filePath) =>
		Path.GetRelativePath(baseDirectory, filePath).Replace(Path.DirectorySeparatorChar, '/');

	/// <summary>
	/// The solution formats discovery recognises, in the order it prefers them when a directory holds
	/// both.
	/// </summary>
	private static readonly string[] SolutionExtensions = [".sln", ".slnx"];

	/// <summary>
	/// Finds the nearest solution at or above <paramref name="path"/>, in either the classic
	/// <c>.sln</c> format or the XML <c>.slnx</c> one that <c>dotnet new sln</c> writes as of the .NET
	/// 10 SDK.
	/// </summary>
	/// <remarks>
	/// Each extension is checked exactly, because on Windows the pattern <c>*.sln</c> also matches
	/// <c>.slnx</c>, which would make the pick depend on the order the files are listed in.
	/// </remarks>
	/// <param name="path">The directory or file to start the search from.</param>
	/// <returns>The solution's full path, or an empty string when there is none.</returns>
	internal static string FindSolutionAbove(string path) =>
		FindFileAbove(path, stopAtRepositoryRoot: true, directory => SolutionExtensions
			.Select(extension => Directory.GetFiles(directory, $"*{extension}")
				.FirstOrDefault(file => Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase)))
			.FirstOrDefault(file => file is not null));

	/// <summary>
	/// Whether a solution is in the XML <c>.slnx</c> format rather than the classic text one.
	/// </summary>
	/// <param name="solutionFilePath">The solution's path.</param>
	/// <returns><see langword="true"/> for an <c>.slnx</c> file.</returns>
	internal static bool IsSlnx(string solutionFilePath) =>
		Path.GetExtension(solutionFilePath).Equals(".slnx", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Finds the nearest project at or above <paramref name="path"/>, without leaving the repository.
	/// </summary>
	/// <param name="path">The directory or file to start the search from.</param>
	/// <returns>The project's full path, or an empty string when there is none.</returns>
	internal static string FindCSProjAbove(string path) =>
		FindFileAbove(path, stopAtRepositoryRoot: true, directory => Directory.GetFiles(directory, "*.csproj").FirstOrDefault());

	internal static string[] FindCSCodeBelow(string path) =>
			FindFilesBelow(path, "*.cs");

	internal static string FindFileAbove(string path, string pattern) =>
		FindFileAbove(path, stopAtRepositoryRoot: false, directory => Directory.GetFiles(directory, pattern).FirstOrDefault());

	/// <summary>
	/// Walks up from <paramref name="path"/> and returns the first file <paramref name="findIn"/>
	/// picks out of a directory.
	/// </summary>
	/// <param name="path">The directory or file to start the search from.</param>
	/// <param name="stopAtRepositoryRoot">Whether to stop after the first directory that holds a
	/// <c>.git</c> folder or file, so a workspace solution or project above the repository is never
	/// picked up.</param>
	/// <param name="findIn">Picks a file from the given directory, or returns <see langword="null"/>
	/// to move on to its parent.</param>
	/// <returns>The file's full path, or an empty string when no directory had one.</returns>
	private static string FindFileAbove(string path, bool stopAtRepositoryRoot, Func<string, string?> findIn)
	{
		bool isFile = File.Exists(path);
		string currentDir = isFile
			? Path.GetDirectoryName(path) ?? string.Empty
			: path;

		while (!string.IsNullOrWhiteSpace(currentDir))
		{
			if (!Directory.Exists(currentDir))
			{
				// A guessed starting directory may not exist; its nearest existing ancestor is where
				// the walk really begins.
				currentDir = Path.GetDirectoryName(currentDir) ?? string.Empty;
				continue;
			}

			string? found = findIn(currentDir);
			if (found is not null)
			{
				return Path.GetFullPath(found);
			}

			if (stopAtRepositoryRoot && IsRepositoryRoot(currentDir))
			{
				break;
			}

			currentDir = Path.GetDirectoryName(currentDir) ?? string.Empty;
		}

		return string.Empty;
	}

	/// <summary>
	/// Whether <paramref name="directory"/> is the root of a Git working tree. A worktree or submodule
	/// has a <c>.git</c> file rather than a folder, and is a root all the same.
	/// </summary>
	/// <param name="directory">The directory to check.</param>
	/// <returns><see langword="true"/> when the directory holds <c>.git</c>.</returns>
	internal static bool IsRepositoryRoot(string directory)
	{
		string gitPath = Path.Join(directory, ".git");
		return Directory.Exists(gitPath) || File.Exists(gitPath);
	}

	/// <summary>
	/// Matches a project entry of a classic <c>.sln</c> and captures the project's path, relative to
	/// the solution: <c>Project("{type}") = "Name", "Name\Name.csproj", "{guid}"</c>.
	/// </summary>
	[GeneratedRegex(@"^\s*Project\(""[^""]*""\)\s*=\s*""[^""]*""\s*,\s*""(?<path>[^""]+)""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
	private static partial Regex SlnProjectLine();

	/// <summary>
	/// Whether <paramref name="solutionFilePath"/> lists <paramref name="projectFilePath"/> among its
	/// projects, in either solution format.
	/// </summary>
	/// <param name="solutionFilePath">The <c>.sln</c> or <c>.slnx</c> file.</param>
	/// <param name="projectFilePath">The project to look for.</param>
	/// <returns><see langword="true"/> when the solution references the project.</returns>
	internal static bool SolutionContainsProject(string solutionFilePath, string projectFilePath)
	{
		string solutionDir = Path.GetDirectoryName(Path.GetFullPath(solutionFilePath)) ?? string.Empty;
		string content = File.ReadAllText(solutionFilePath);
		IEnumerable<string> relativePaths;
		if (IsSlnx(solutionFilePath))
		{
			try
			{
				relativePaths = [.. XDocument.Parse(content).Descendants("Project")
					.Select(project => (string?)project.Attribute("Path"))
					.OfType<string>()];
			}
			catch (System.Xml.XmlException)
			{
				return false;
			}
		}
		else
		{
			relativePaths = SlnProjectLine().Matches(content).Select(match => match.Groups["path"].Value);
		}

		// Solutions are written on Windows as often as not, so either separator may appear, and the
		// comparison ignores case as Windows and macOS file systems do.
		string target = Path.GetFullPath(projectFilePath);
		return relativePaths.Any(relativePath =>
			string.Equals(
				Path.GetFullPath(Path.Join(solutionDir, relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar))),
				target,
				StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Finds the project and solution <c>test</c> works on, and refuses a solution that does not list
	/// the project, before anything is gathered, sent or written.
	/// </summary>
	/// <param name="path">The directory or file to start the search from.</param>
	/// <param name="solutionFilePath">The solution found.</param>
	/// <param name="projectFilePath">The project found.</param>
	/// <exception cref="InvalidOperationException">No project and solution were found, or the solution
	/// does not reference the project.</exception>
	internal static void FindTestProjectAndSolution(string path, out string solutionFilePath, out string projectFilePath)
	{
		if (!FindProjectAndSolutionFilePaths(path, out solutionFilePath, out projectFilePath))
		{
			throw new InvalidOperationException("Could not find project and solution files.");
		}

		// Everything below the solution's folder is sent, and the test project is added to the
		// solution, so a workspace solution that merely sits above the project would leak unrelated
		// code and edit a solution that has nothing to do with it.
		if (!SolutionContainsProject(solutionFilePath, projectFilePath))
		{
			throw new InvalidOperationException($"{Path.GetFileNameWithoutExtension(projectFilePath)} is not in {Path.GetFileName(solutionFilePath)}.");
		}
	}

	internal static string[] FindFilesBelow(string path, string pattern)
	{
		bool isFile = File.Exists(path);
		string currentDir = isFile
			? Path.GetDirectoryName(path) ?? string.Empty
			: path;

		if (string.IsNullOrWhiteSpace(currentDir))
		{
			return [];
		}

		// Walk one directory at a time so that build output and source control folders are pruned
		// rather than walked and then filtered, and so that a directory the user can't read (a
		// root-owned Docker volume, an obj left by sudo dotnet build) is skipped instead of throwing.
		List<string> files = [];
		Stack<string> pending = new([currentDir]);
		while (pending.TryPop(out string? directory))
		{
			files.AddRange(Directory.EnumerateFiles(directory, pattern, SingleDirectoryEnumeration));
			foreach (string subdirectory in Directory.EnumerateDirectories(directory, "*", SingleDirectoryEnumeration))
			{
				if (!ExcludedDirectoryNames.Contains(Path.GetFileName(subdirectory), StringComparer.OrdinalIgnoreCase))
				{
					pending.Push(subdirectory);
				}
			}
		}

		return [.. files.Where(filePath => !IsBuildOutputOrGenerated(Path.GetRelativePath(currentDir, filePath)))];
	}

	/// <summary>
	/// Lists one directory, skipping entries it can't read and never following a symbolic link or
	/// junction out of the tree.
	/// </summary>
	private static readonly EnumerationOptions SingleDirectoryEnumeration = new()
	{
		RecurseSubdirectories = false,
		IgnoreInaccessible = true,
		AttributesToSkip = FileAttributes.ReparsePoint,
		MatchType = MatchType.Win32,
	};

	/// <summary>
	/// Directories whose contents the build or source control writes, not the user.
	/// </summary>
	private static readonly string[] ExcludedDirectoryNames = ["bin", "obj", ".git"];

	/// <summary>
	/// File name endings the build and designers use for machine-generated sources.
	/// </summary>
	private static readonly string[] GeneratedFileSuffixes = [".g.cs", ".g.i.cs", ".designer.cs"];

	/// <summary>
	/// Whether a file found below the search root is build output or generated code, which would only
	/// cost tokens and crowd out the user's own code if it were sent to the model.
	/// </summary>
	/// <param name="relativePath">The file's path relative to the search root, so that directories
	/// above the root never count.</param>
	/// <returns><see langword="true"/> when the file should be left out.</returns>
	internal static bool IsBuildOutputOrGenerated(string relativePath)
	{
		string[] segments = relativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
		if (segments.Length == 0)
		{
			return false;
		}

		bool underExcludedDirectory = segments[..^1].Any(segment =>
			ExcludedDirectoryNames.Contains(segment, StringComparer.OrdinalIgnoreCase));
		string fileName = segments[^1];
		bool generated = GeneratedFileSuffixes.Any(suffix =>
			fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

		return underExcludedDirectory || generated;
	}

	internal static bool FindProjectAndSolutionFilePaths(string path, out string solutionFilePath, out string projectFilePath)
	{
		solutionFilePath = FindSolutionAbove(path);
		projectFilePath = FindCSProjAbove(path);

		bool foundSolution = !string.IsNullOrEmpty(solutionFilePath);
		if (!foundSolution)
		{
			return false;
		}

		string solutionDir = Path.GetDirectoryName(solutionFilePath) ?? string.Empty;

		// The upward walk does not stop at the solution, so from a solution root it can reach a
		// project that sits above the repository and has nothing to do with it.
		if (!string.IsNullOrEmpty(projectFilePath) && !IsAtOrBelow(Path.GetDirectoryName(projectFilePath) ?? string.Empty, solutionDir))
		{
			projectFilePath = string.Empty;
		}

		if (string.IsNullOrEmpty(projectFilePath))
		{
			string solutionName = Path.GetFileNameWithoutExtension(solutionFilePath);
			string projectDir = Path.Join(solutionDir, solutionName);

			// A <SolutionName>/ folder can exist without a project in it, such as the bin/ and obj/
			// left behind when the project moved to src/<SolutionName>/. Only a project inside it
			// counts; otherwise the search below the solution still runs.
			projectFilePath = FindProjectIn(projectDir, solutionName);
			if (string.IsNullOrEmpty(projectFilePath))
			{
				projectFilePath = FindProjectNamedAfterSolutionBelow(solutionDir, solutionName);
			}
		}

		return !string.IsNullOrEmpty(projectFilePath);
	}

	/// <summary>
	/// Finds a project directly inside <paramref name="directory"/>, preferring one named
	/// <paramref name="projectName"/>, without looking above or below it.
	/// </summary>
	/// <param name="directory">The directory to look in, which need not exist.</param>
	/// <param name="projectName">The preferred project's file name without its extension.</param>
	/// <returns>The project's full path, or an empty string when the directory holds none.</returns>
	internal static string FindProjectIn(string directory, string projectName)
	{
		if (!Directory.Exists(directory))
		{
			return string.Empty;
		}

		string named = Path.Join(directory, $"{projectName}.csproj");
		string? found = File.Exists(named)
			? named
			: Directory.GetFiles(directory, "*.csproj").Order(StringComparer.Ordinal).FirstOrDefault();
		return found is null ? string.Empty : Path.GetFullPath(found);
	}

	/// <summary>
	/// Whether <paramref name="directory"/> is <paramref name="root"/> or lies beneath it.
	/// </summary>
	/// <param name="directory">The directory to check.</param>
	/// <param name="root">The directory it should be inside.</param>
	/// <returns><see langword="true"/> when <paramref name="directory"/> is inside <paramref name="root"/>.</returns>
	private static bool IsAtOrBelow(string directory, string root)
	{
		string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(directory));
		return relative == "."
			|| (!Path.IsPathRooted(relative)
				&& relative != ".."
				&& !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
				&& !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal));
	}

	/// <summary>
	/// Finds the project named after the solution anywhere below the solution directory, which covers
	/// layouts such as <c>src/&lt;Name&gt;/&lt;Name&gt;.csproj</c>.
	/// </summary>
	/// <param name="solutionDir">The directory holding the solution file.</param>
	/// <param name="solutionName">The solution's file name without its extension.</param>
	/// <returns>The project's full path, or an empty string when there is no such project or more
	/// than one, since picking between them would be a guess.</returns>
	internal static string FindProjectNamedAfterSolutionBelow(string solutionDir, string solutionName)
	{
		string[] matches = FindFilesBelow(solutionDir, $"{solutionName}.csproj");
		return matches.Length == 1 ? Path.GetFullPath(matches[0]) : string.Empty;
	}
}

internal class DocumentCommand : CodeReviewCommand
{
	internal override Request TaskRequest
	{
		get
		{
			Request taskRequest = new()
			{
				Name = "Generate Documentation",
				Description = "Add documentation comments to these code files.",
			};

			string currentDirectory = Directory.GetCurrentDirectory();
			string projectFilePath = FindDocumentProjectFilePath(currentDirectory);
			if (string.IsNullOrEmpty(projectFilePath))
			{
				throw new InvalidOperationException($"Could not find a .csproj at or above {currentDirectory}.");
			}

			string projectDirectory = Path.GetDirectoryName(projectFilePath) ?? string.Empty;
			IEnumerable<string> filePaths = FindCSCodeBelow(projectFilePath);
			foreach (string filePath in filePaths)
			{
				taskRequest.Files.Add(new FileDefinition()
				{
					FilePath = RequestPath(projectDirectory, filePath),
					Purpose = "C# Code File",
					Contents = File.ReadAllText(filePath),
				});
			}

			return taskRequest;
		}
	}

	/// <summary>
	/// Finds the project <c>document</c> works on. It only gathers files below the project, so a
	/// solution is not required: without one, the nearest project at or above <paramref name="path"/>
	/// is used. Inside a solution the same lookup as <c>test</c> runs, so a project above the
	/// solution's directory is never picked from a solution root.
	/// </summary>
	/// <param name="path">The directory or file to start the search from.</param>
	/// <returns>The project's path, or an empty string when none is found.</returns>
	internal static string FindDocumentProjectFilePath(string path)
	{
		if (FindProjectAndSolutionFilePaths(path, out string solutionFilePath, out string projectFilePath))
		{
			return projectFilePath;
		}

		return string.IsNullOrEmpty(solutionFilePath) ? FindCSProjAbove(path) : string.Empty;
	}
}

internal partial class TestCommand : CodeReviewCommand
{
	/// <summary>
	/// The instructions sent to the model with the code to test. Its rules and worked example have to
	/// agree with the MSTest version and the <c>.editorconfig</c> the generated tests will be built
	/// under, or a model that follows them faithfully writes tests that do not compile.
	/// </summary>
	internal const string TestTaskDescription = @"
**Task:**

Generate **comprehensive and maintainable unit tests** for the provided C# classes. The tests should:

- Target **.NET 8** and **.NET 9** frameworks.
- Utilize modern C# features that the test project's target framework supports by default (C# 12 for `net8.0`), such as records, enhanced pattern matching, nullable reference types, target-typed `new` expressions, and collection expressions.
- Be written using the **MSTest** framework.
- Cover all properties and methods thoroughly, including normal scenarios, edge cases, and error handling.
- Follow strict coding conventions and standards outlined below.

---

**Output Requirements:**

1. **Deliverable Format:**
   - Provide the test class as **fully executable C# code**.
   - Include necessary `using` directives (but exclude `using Microsoft.VisualStudio.TestTools.UnitTesting;` as it is preconfigured).
   - Write a single, cohesive test class unless otherwise specified.
   - Do not use underscores in test names (for example, use `MyMethodNullInputShouldThrowArgumentNullException` instead of `My_Method_Null_Input_Should_Throw_ArgumentNullException`).

2. **Code Style and Organization:**
   - Use **file-scoped namespaces**.
   - Place `using` directives **within** the namespace.
   - Follow **PascalCase** for public members and **camelCase** for private fields and local variables.
   - Use **explicit types** for local variables; do not use `var`.
   - Avoid **underscores** in identifiers.
   - Ensure clean formatting with tabs (size 4) and UTF-8 encoding, including a **final newline**.
   - Don't include using declarations for any namespaces that are already globally imported in the project.
   - Don't include any `using` directives for namespaces that are not used in the test class.

3. **Test Method Design:**
   - Use **descriptive test method names** that reflect the behavior being tested.
   - Organize methods into logical groups (e.g., **properties**, **methods**, **error conditions**).
   - Include **XML documentation comments** for each method describing its purpose and key scenarios covered.
   - Add inline comments for **complex logic** where necessary.

4. **Testing Guidelines:**
   - Validate properties for:
	 - Default values and initial states.
	 - Valid and invalid inputs, including **null**, **empty**, and **edge values**.
	 - Behavior of any applied **data annotations** or **custom validation attributes**.
   - Test methods for:
	 - All overloads and execution paths, including asynchronous scenarios.
	 - Exception handling using `Assert.ThrowsExactly<T>()` (or `Assert.ThrowsExactlyAsync<T>()` for asynchronous code) for verifying exception types and messages. `Assert.ThrowsException<T>()` was removed in MSTest 4 and must not be used.
   - Use `[DataRow]` or `[DynamicData]` for data-driven tests when applicable.
   - Ensure all tests are **self-contained** and **independent**.
   - No mocking library is referenced by the test project, so isolate the system under test with **hand-written fakes or stubs**.

5. **Modern C# Features:**
   - Use modern features to simplify and improve test clarity, such as:
	 - Enhanced pattern matching.
	 - Target-typed `new`.
	 - Nullable reference types with warnings resolved.

6. **Additional Considerations:**
   - Include `[TestInitialize]` and `[TestCleanup]` methods if needed for setup and teardown.
   - Verify thread safety if applicable, using multi-threaded test scenarios.
   - Incorporate localization tests using `CultureInfo` where relevant.
   - Treat all code analysis warnings as errors and resolve them.

7. **Documentation:**
   - Write clear XML comments for each test method, summarizing:
	 - What is being tested.
	 - Why the test is necessary.
	 - Expected outcomes.

8. **Best Practices:**
   - Avoid **magic numbers** or **hardcoded strings**—use constants or enums.
   - Ensure maintainable test logic by refactoring repetitive code into helper methods.

---

**Example Output:**

```csharp
namespace MyNamespace.Tests;

using System;

[TestClass]
public class MyClassTests
{
	/// <summary>
	/// Validates that the default value of MyProperty is correctly set.
	/// </summary>
	[TestMethod]
	public void MyPropertyDefaultValueShouldBeExpectedValue()
	{
		// Arrange
		MyClass instance = new();

		// Act
		string result = instance.MyProperty;

		// Assert
		Assert.AreEqual(expected: ""DefaultValue"", actual: result);
	}

	/// <summary>
	/// Verifies that the MyMethod correctly handles null input.
	/// </summary>
	[TestMethod]
	public void MyMethodNullInputShouldThrowArgumentNullException()
	{
		// Arrange
		MyClass instance = new();

		// Act & Assert
		Assert.ThrowsExactly<ArgumentNullException>(() => instance.MyMethod(null!));
	}
}
```";

	internal override Request TaskRequest
	{
		get
		{
			Request taskRequest = new()
			{
				Name = "Generate Code Tests",
				Description = TestTaskDescription,
			};

			FindTestProjectAndSolution(Directory.GetCurrentDirectory(), out string solutionFilePath, out string projectFilePath);

			// refuse before the request is sent, so a run from the wrong folder isn't billed
			EnsureNotATestProject(projectFilePath);

			string solutionDirectory = Path.GetDirectoryName(solutionFilePath) ?? string.Empty;
			IEnumerable<string> filePaths = FindCSCodeBelow(solutionFilePath);
			foreach (string filePath in filePaths)
			{
				taskRequest.Files.Add(new FileDefinition()
				{
					FilePath = RequestPath(solutionDirectory, filePath),
					Purpose = "C# Code File",
					Contents = File.ReadAllText(filePath),
				});
			}

			string editorConfigFilePath = FindFileAbove(solutionFilePath, ".editorconfig");
			if (!string.IsNullOrEmpty(editorConfigFilePath))
			{
				taskRequest.Files.Add(new FileDefinition()
				{
					FilePath = RequestPath(solutionDirectory, editorConfigFilePath),
					Purpose = "EditorConfig File",
					Contents = File.ReadAllText(editorConfigFilePath),
				});
			}

			return taskRequest;
		}
	}

	/// <summary>
	/// The MSTest.Sdk version a scaffolded test project asks for when no <c>global.json</c> above the
	/// solution pins one.
	/// </summary>
	internal const string MSTestSdkVersion = "4.3.3";

	internal override void Setup(Settings settings)
	{
		base.Setup(settings);
		ScaffoldTestProject(Directory.GetCurrentDirectory());
	}

	/// <summary>
	/// Throws when <paramref name="projectFilePath"/> is itself a test project.
	/// </summary>
	/// <remarks>
	/// The project is the nearest one at or above the current directory, so a run from inside
	/// <c>Foo.Test/</c> resolves to <c>Foo.Test</c>. Scaffolding tests for it would add a
	/// <c>Foo.Test.Test</c> project to the solution and ask the model to test the tests.
	/// </remarks>
	/// <param name="projectFilePath">The project the command resolved to.</param>
	/// <exception cref="InvalidOperationException">The project is a test project.</exception>
	internal static void EnsureNotATestProject(string projectFilePath)
	{
		if (IsTestProject(projectFilePath))
		{
			string projectName = Path.GetFileNameWithoutExtension(projectFilePath);
			throw new InvalidOperationException($"{projectName} is a test project. Run oai test from the project under test, not its test project.");
		}
	}

	/// <summary>
	/// Reports whether a project is a test project: one named <c>*.Test</c> or <c>*.Tests</c>, built
	/// with <c>MSTest.Sdk</c>, referencing <c>Microsoft.NET.Test.Sdk</c>, or setting
	/// <c>IsTestProject</c> to true.
	/// </summary>
	/// <param name="projectFilePath">The project file to inspect.</param>
	/// <returns><see langword="true"/> when the project is a test project.</returns>
	internal static bool IsTestProject(string projectFilePath)
	{
		string projectName = Path.GetFileNameWithoutExtension(projectFilePath);
		if (projectName.EndsWith(".Test", StringComparison.OrdinalIgnoreCase) || projectName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		string content = File.ReadAllText(projectFilePath);
		return content.Contains("MSTest.Sdk", StringComparison.OrdinalIgnoreCase)
			|| content.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)
			|| IsTestProjectPropertyPattern().IsMatch(content);
	}

	[GeneratedRegex(@"<IsTestProject>\s*true\s*</IsTestProject>", RegexOptions.IgnoreCase)]
	private static partial Regex IsTestProjectPropertyPattern();

	/// <summary>
	/// Adds a test project for the project found from <paramref name="path"/> to its solution, unless
	/// the solution already has one.
	/// </summary>
	/// <param name="path">The directory or file to start the project and solution search from.</param>
	internal static void ScaffoldTestProject(string path)
	{
		FindTestProjectAndSolution(path, out string solutionFilePath, out string projectFilePath);

		EnsureNotATestProject(projectFilePath);

		string solutionDir = Path.GetDirectoryName(solutionFilePath) ?? string.Empty;
		string projectName = Path.GetFileNameWithoutExtension(projectFilePath);
		string testProjectName = $"{projectName}.Test";
		string testProjectDir = Path.Join(solutionDir, testProjectName);
		string testProjectFilePath = Path.Join(testProjectDir, $"{testProjectName}.csproj");
		string testNamespace = $"{ProjectNamespace(projectName, File.ReadAllText(projectFilePath))}.Test";
		string testClassName = $"{ToIdentifier(projectName)}Tests";
		string testFileName = $"{testClassName}.cs";
		string testFilePath = Path.Join(testProjectDir, testFileName);

		Directory.CreateDirectory(testProjectDir);
		if (!File.Exists(testProjectFilePath))
		{
			File.WriteAllText(testProjectFilePath, TestProjectContent(projectFilePath, testProjectDir, IsMSTestSdkPinned(solutionDir), SelectsMicrosoftTestingPlatform(solutionDir)));
		}

		if (!File.Exists(testFilePath))
		{
			File.WriteAllText(testFilePath, $"namespace {testNamespace};\r\n\r\n[TestClass]\r\npublic class {testClassName}\r\n{{\r\n}}\r\n");
		}

		// add the test project to the solution, matching its exact path so that a sibling whose name
		// merely starts with the same text (Sample.Tests, Sample.TestHelpers) does not count as it
		string solutionContent = File.ReadAllText(solutionFilePath);
		if (IsSlnx(solutionFilePath))
		{
			string updatedContent = AddProjectToSlnx(solutionContent, $"{testProjectName}/{testProjectName}.csproj");
			if (updatedContent != solutionContent)
			{
				File.WriteAllText(solutionFilePath, updatedContent);
			}
		}
		else if (!solutionContent.Contains($"\"{testProjectName}\\{testProjectName}.csproj\"", StringComparison.OrdinalIgnoreCase))
		{
			string projectGuid = Guid.NewGuid().ToString("B").ToUpperInvariant();
			string csprojGuid = "{9A19103F-16F7-4668-BE54-9A1E7A4F7556}";
			string projectEntry = $"Project(\"{csprojGuid}\") = \"{testProjectName}\", \"{testProjectName}\\{testProjectName}.csproj\", \"{projectGuid}\"\nEndProject";
			solutionContent = InsertProjectEntry(solutionContent, projectEntry);
			solutionContent = AddProjectConfigurations(solutionContent, projectGuid);
			File.WriteAllText(solutionFilePath, solutionContent);
		}
	}

	/// <summary>
	/// Adds a <c>Project</c> element to an <c>.slnx</c> solution, unless the solution already lists
	/// that project.
	/// </summary>
	/// <remarks>
	/// The element is written into the text rather than through a re-serialized
	/// <see cref="XDocument"/>, so the rest of the file keeps its formatting. It goes last, indented one
	/// step inside the closing tag and using the file's own line endings. A project already listed
	/// counts wherever it sits (a solution folder included), however its separators are written, and
	/// in any case, because Windows paths are.
	/// </remarks>
	/// <param name="solutionContent">The solution file's current content.</param>
	/// <param name="projectPath">The project's path relative to the solution, with forward slashes.</param>
	/// <returns>The solution content with the project listed once.</returns>
	internal static string AddProjectToSlnx(string solutionContent, string projectPath)
	{
		XDocument solution = XDocument.Parse(solutionContent);
		bool listed = solution.Descendants("Project").Any(project =>
			string.Equals(((string?)project.Attribute("Path"))?.Replace('\\', '/'), projectPath, StringComparison.OrdinalIgnoreCase));
		if (listed)
		{
			return solutionContent;
		}

		string newline = "\n".NormalizeLineEndings(solutionContent.DetermineLineEndings());
		string element = $"<Project Path=\"{projectPath}\" />";

		// A solution with nothing in it may be written as a single self-closing element.
		Match empty = EmptySolutionPattern().Match(solutionContent);
		if (empty.Success)
		{
			string replacement = $"<Solution{empty.Groups["attributes"].Value.TrimEnd()}>{newline}  {element}{newline}</Solution>";
			return solutionContent.Remove(empty.Index, empty.Length).Insert(empty.Index, replacement);
		}

		int closeIndex = solutionContent.LastIndexOf("</Solution>", StringComparison.Ordinal);
		int lineStart = solutionContent.LastIndexOf('\n', Math.Max(closeIndex - 1, 0)) + 1;
		string indent = solutionContent[lineStart..closeIndex];
		return string.IsNullOrWhiteSpace(indent)
			? solutionContent.Insert(lineStart, $"{indent}  {element}{newline}")
			: solutionContent.Insert(closeIndex, $"{newline}  {element}{newline}");
	}

	[GeneratedRegex(@"<Solution(?<attributes>(\s+[^>]*?)?)\s*/>")]
	private static partial Regex EmptySolutionPattern();

	/// <summary>
	/// Builds a test project file that builds as written.
	/// </summary>
	/// <remarks>
	/// MSTest.Sdk brings the test framework and the adapter; the target framework and the reference to
	/// the project under test are the two things it cannot know. The MSTest namespace is imported by
	/// the project rather than left to MSTest.Sdk, which only does so under <c>ImplicitUsings</c>, and
	/// the generation prompt tells the model it is already there. A bare <c>Microsoft.NET.Sdk</c>
	/// project with none of this failed the solution's build on its first line.
	/// </remarks>
	/// <param name="projectFilePath">The project under test.</param>
	/// <param name="testProjectDir">The directory the test project is written to.</param>
	/// <param name="msTestSdkPinned">
	/// Whether a <c>global.json</c> already pins MSTest.Sdk, in which case the project names it without
	/// a version so the pin decides.
	/// </param>
	/// <param name="microsoftTestingPlatformSelected">
	/// Whether a <c>global.json</c> already makes <c>dotnet test</c> use Microsoft.Testing.Platform. When
	/// it doesn't, the project opts back into VSTest, because MSTest.Sdk 4 defaults to
	/// Microsoft.Testing.Platform and the .NET 10 SDK refuses to run such a project in VSTest mode,
	/// failing <c>dotnet test</c> for the whole solution.
	/// </param>
	/// <returns>The test project file's content, with Windows newlines.</returns>
	internal static string TestProjectContent(string projectFilePath, string testProjectDir, bool msTestSdkPinned, bool microsoftTestingPlatformSelected)
	{
		string sdk = msTestSdkPinned ? "MSTest.Sdk" : $"MSTest.Sdk/{MSTestSdkVersion}";
		string targetFramework = TestTargetFramework(File.ReadAllText(projectFilePath));
		string reference = Path.GetRelativePath(testProjectDir, projectFilePath).Replace('/', '\\');
		string useVSTest = microsoftTestingPlatformSelected ? string.Empty : "\r\n    <UseVSTest>true</UseVSTest>";

		// A .NET Framework project defaults to C# 7.3, which can't compile the scaffold's own global
		// using or the file-scoped namespace the test file is written with.
		string langVersion = DotNetCoreFrameworkPattern().IsMatch(targetFramework)
			? string.Empty
			: "\r\n    <LangVersion>latest</LangVersion>";

		return $"<Project Sdk=\"{sdk}\">\r\n  <PropertyGroup>\r\n    <TargetFramework>{targetFramework}</TargetFramework>{langVersion}{useVSTest}\r\n  </PropertyGroup>\r\n\r\n  <ItemGroup>\r\n    <ProjectReference Include=\"{reference}\" />\r\n    <Using Include=\"Microsoft.VisualStudio.TestTools.UnitTesting\" />\r\n  </ItemGroup>\r\n</Project>\r\n";
	}

	/// <summary>
	/// Chooses the framework a test project for the given project should target.
	/// </summary>
	/// <remarks>
	/// The first framework the project declares, so the reference resolves. A <c>netstandard</c>
	/// library cannot host a test run, and a project that inherits its frameworks from an SDK declares
	/// none; both get the framework this tool is running on, which the machine is known to have. So
	/// does a framework given as an MSBuild property such as <c>$(LibraryTargetFrameworks)</c>, which
	/// this raw read can't evaluate, and a framework inside an XML comment is not declared at all. A
	/// .NET (Core) framework is preferred over a .NET Framework one wherever it appears in the list,
	/// because a .NET Framework test project compiles as C# 7.3 by default. A .NET (Core) framework
	/// below <c>net8.0</c> gives way to a newer one the project declares, or is raised to
	/// <c>net8.0</c>, because MSTest 4 cannot run tests there.
	/// </remarks>
	/// <param name="projectContent">The project file's content.</param>
	/// <returns>A target framework moniker.</returns>
	internal static string TestTargetFramework(string projectContent)
	{
		string[] declared = [.. TargetFrameworkPattern().Matches(XmlCommentPattern().Replace(projectContent, string.Empty))
			.SelectMany(match => match.Groups["frameworks"].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			.Where(framework => !framework.Contains("$(", StringComparison.Ordinal))
			.Where(framework => !framework.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase))];

		if (declared.Length == 0)
		{
			return $"net{Environment.Version.Major}.0";
		}

		// Only .NET Framework (or another non-Core family) declared: use it as is.
		string? first = declared.FirstOrDefault(framework => DotNetCoreFrameworkPattern().IsMatch(framework));
		if (first is null)
		{
			return declared[0];
		}

		Match core = DotNetCoreFrameworkPattern().Match(first);
		if (int.Parse(core.Groups["major"].Value, CultureInfo.InvariantCulture) >= MSTestMinimumDotNetMajor)
		{
			return first;
		}

		// MSTest 4 has no .NET (Core) adapter below net8.0, so prefer a newer framework the project
		// already declares, and otherwise raise this one to the floor, which can still reference it.
		string? supported = declared.FirstOrDefault(framework =>
		{
			Match candidate = DotNetCoreFrameworkPattern().Match(framework);
			return candidate.Success && int.Parse(candidate.Groups["major"].Value, CultureInfo.InvariantCulture) >= MSTestMinimumDotNetMajor;
		});

		return supported ?? $"net{MSTestMinimumDotNetMajor}.0{core.Groups["platform"].Value}";
	}

	/// <summary>
	/// The oldest .NET (Core) major version MSTest 4 ships a test adapter for. A test project targeting
	/// an older one restores the .NET Framework adapter and crashes at run time.
	/// </summary>
	internal const int MSTestMinimumDotNetMajor = 8;

	[GeneratedRegex(@"^net(?:coreapp)?(?<major>\d+)\.\d+(?<platform>-.*)?$", RegexOptions.IgnoreCase)]
	private static partial Regex DotNetCoreFrameworkPattern();

	/// <summary>
	/// Whether the <c>global.json</c> nearest the solution directory selects Microsoft.Testing.Platform as
	/// the <c>dotnet test</c> runner, through <c>"test": { "runner": "Microsoft.Testing.Platform" }</c>.
	/// </summary>
	/// <param name="solutionDir">The directory holding the solution file.</param>
	/// <returns><see langword="true"/> when that runner is selected; <see langword="false"/> when there is
	/// no <c>global.json</c>, it selects another runner or none, or it can't be read as JSON.</returns>
	internal static bool SelectsMicrosoftTestingPlatform(string solutionDir)
	{
		string globalJsonPath = FindFileAbove(solutionDir, "global.json");
		if (string.IsNullOrEmpty(globalJsonPath))
		{
			return false;
		}

		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(globalJsonPath), new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true,
			});

			return document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty("test", out JsonElement test)
				&& test.ValueKind == JsonValueKind.Object
				&& test.TryGetProperty("runner", out JsonElement runner)
				&& runner.ValueKind == JsonValueKind.String
				&& string.Equals(runner.GetString(), "Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase);
		}
		catch (JsonException)
		{
			return false;
		}
	}

	/// <summary>
	/// Whether a <c>global.json</c> at or above the solution directory pins MSTest.Sdk.
	/// </summary>
	/// <param name="solutionDir">The directory holding the solution file.</param>
	/// <returns><see langword="true"/> when an <c>msbuild-sdks</c> entry names MSTest.Sdk.</returns>
	internal static bool IsMSTestSdkPinned(string solutionDir)
	{
		string globalJsonPath = FindFileAbove(solutionDir, "global.json");
		return !string.IsNullOrEmpty(globalJsonPath)
			&& File.ReadAllText(globalJsonPath).Contains("\"MSTest.Sdk\"", StringComparison.Ordinal);
	}

	/// <summary>
	/// Chooses the namespace the project under test's code lives in, as the .NET SDK does.
	/// </summary>
	/// <remarks>
	/// A literal <c>RootNamespace</c> the project sets wins. Otherwise each dot-separated part of the
	/// project name becomes an identifier, so <c>my-app</c> gives <c>my_app</c>, as
	/// <c>dotnet new</c> writes it.
	/// </remarks>
	/// <param name="projectName">The project file's name without its extension.</param>
	/// <param name="projectContent">The project file's content.</param>
	/// <returns>A namespace that compiles.</returns>
	internal static string ProjectNamespace(string projectName, string projectContent)
	{
		string rootNamespace = RootNamespacePattern().Match(projectContent).Groups["namespace"].Value.Trim();
		if (rootNamespace.Length > 0 && !rootNamespace.Contains("$(", StringComparison.Ordinal))
		{
			return rootNamespace;
		}

		return string.Join('.', projectName.Split('.').Select(ToIdentifier));
	}

	/// <summary>
	/// Turns a name into a C# identifier: each character an identifier can't hold becomes <c>_</c>,
	/// and a name that starts with a digit, or is empty, gets a leading <c>_</c>.
	/// </summary>
	/// <param name="name">The name to convert.</param>
	/// <returns>A valid identifier.</returns>
	internal static string ToIdentifier(string name)
	{
		string identifier = new([.. name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_')]);
		return identifier.Length == 0 || char.IsDigit(identifier[0]) ? $"_{identifier}" : identifier;
	}

	[GeneratedRegex(@"<RootNamespace>(?<namespace>[^<]*)</RootNamespace>")]
	private static partial Regex RootNamespacePattern();

	[GeneratedRegex(@"<TargetFrameworks?>(?<frameworks>[^<]*)</TargetFrameworks?>")]
	private static partial Regex TargetFrameworkPattern();

	[GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
	private static partial Regex XmlCommentPattern();
}
