// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.OAICLI.Test;

/// <summary>
/// Covers the pure helpers on <see cref="CodeReviewCommand"/>: trailing newline normalization and
/// the project/solution discovery walk. Neither touches the network, so both are safe to exercise
/// on every platform.
/// </summary>
[TestClass]
public sealed class CodeReviewCommandTests
{
	/// <summary>
	/// The source files <see cref="FindCSCodeBelowCollectsSourcesRecursively"/> expects back, in the
	/// order it sorts them into.
	/// </summary>
	private static readonly string[] ExpectedSourceFileNames = ["Deep.cs", "Top.cs"];

	/// <summary>
	/// The one file <see cref="FindCSCodeBelowSkipsBuildOutputAndGeneratedSources"/> expects back.
	/// </summary>
	private static readonly string[] OnlyHandWrittenSourceFileName = ["Top.cs"];

	/// <summary>
	/// A scratch directory unique to the running test, removed during cleanup.
	/// </summary>
	private string workingDirectory = string.Empty;

	/// <summary>
	/// Creates the scratch directory the discovery tests build their fixtures inside.
	/// </summary>
	[TestInitialize]
	public void TestInitialize()
	{
		workingDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
		_ = Directory.CreateDirectory(workingDirectory);
	}

	/// <summary>
	/// Removes the scratch directory so the tests stay self contained.
	/// </summary>
	[TestCleanup]
	public void TestCleanup()
	{
		if (Directory.Exists(workingDirectory))
		{
			Directory.Delete(workingDirectory, recursive: true);
		}
	}

	/// <summary>
	/// The modified content should end with exactly one newline in the original's style. The three
	/// styles are checked together because the method's whole purpose is to preserve whichever one
	/// the original file used.
	/// </summary>
	/// <param name="original">Content standing in for the file on disk.</param>
	/// <param name="modified">Content standing in for the model's reply.</param>
	/// <param name="expected">The reply after normalization.</param>
	[TestMethod]
	[DataRow("first\nsecond\n", "alpha\nbeta", "alpha\nbeta\n", DisplayName = "Unix original keeps LF")]
	[DataRow("first\r\nsecond\r\n", "alpha\nbeta", "alpha\r\nbeta\r\n", DisplayName = "Windows original keeps CRLF")]
	[DataRow("first\rsecond\r", "alpha\nbeta", "alpha\rbeta\r", DisplayName = "Mac original keeps CR")]
	public void EnsureTrainingNewLinePreservesTheOriginalLineEndingStyle(string original, string modified, string expected)
	{
		string result = CodeReviewCommand.EnsureTrainingNewLine(original, modified);

		Assert.AreEqual(expected, result);
	}

	/// <summary>
	/// The reply's own line endings must not survive. A CRLF reply to a LF file has to come back as
	/// LF, otherwise the rewritten file would be mixed.
	/// </summary>
	[TestMethod]
	public void EnsureTrainingNewLineRewritesTheModifiedContentsLineEndings()
	{
		string result = CodeReviewCommand.EnsureTrainingNewLine("first\nsecond\n", "alpha\r\nbeta\r\n");

		Assert.AreEqual("alpha\nbeta\n", result);
	}

	/// <summary>
	/// Leading and trailing whitespace on the reply is stripped before the single newline is added,
	/// so a model that pads its answer with blank lines cannot introduce them into the file.
	/// </summary>
	[TestMethod]
	public void EnsureTrainingNewLineTrimsSurroundingWhitespace()
	{
		string result = CodeReviewCommand.EnsureTrainingNewLine("first\nsecond\n", "  \n\nalpha\n\n  ");

		Assert.AreEqual("alpha\n", result);
	}

	/// <summary>
	/// A reply that already ends in a newline must not gain a second one.
	/// </summary>
	[TestMethod]
	public void EnsureTrainingNewLineDoesNotDoubleAnExistingTrailingNewline()
	{
		string result = CodeReviewCommand.EnsureTrainingNewLine("first\nsecond\n", "alpha\n");

		Assert.AreEqual("alpha\n", result);
	}

	/// <summary>
	/// Running the result back through the method must not change it again, so repeated passes over
	/// the same file converge.
	/// </summary>
	[TestMethod]
	public void EnsureTrainingNewLineIsIdempotent()
	{
		const string original = "first\r\nsecond\r\n";

		string once = CodeReviewCommand.EnsureTrainingNewLine(original, "alpha\nbeta");
		string twice = CodeReviewCommand.EnsureTrainingNewLine(original, once);

		Assert.AreEqual(once, twice);
	}

	/// <summary>
	/// An original with more than one style has no single style to preserve, and the result settles
	/// on LF rather than propagating the mixture.
	/// </summary>
	[TestMethod]
	public void EnsureTrainingNewLineSettlesAMixedOriginalOnUnixEndings()
	{
		string result = CodeReviewCommand.EnsureTrainingNewLine("first\r\nsecond\nthird\r\n", "alpha\r\nbeta");

		Assert.AreEqual("alpha\nbeta\n", result);
	}

	/// <summary>
	/// Discovery starts at the given directory and walks upward, so a solution several levels above
	/// the starting point is still found.
	/// </summary>
	[TestMethod]
	public void FindSolutionAboveWalksUpFromADirectory()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		string nested = Path.Combine(workingDirectory, "one", "two");
		_ = Directory.CreateDirectory(nested);

		string result = CodeReviewCommand.FindSolutionAbove(nested);

		Assert.AreEqual(Path.GetFullPath(solutionPath), result);
	}

	/// <summary>
	/// When the starting point is an existing file the walk begins at its directory rather than
	/// treating the file itself as one.
	/// </summary>
	[TestMethod]
	public void FindCSProjAboveStartsFromTheDirectoryOfAFile()
	{
		string projectPath = Path.Combine(workingDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);
		string sourcePath = Path.Combine(workingDirectory, "Program.cs");
		File.WriteAllText(sourcePath, string.Empty);

		string result = CodeReviewCommand.FindCSProjAbove(sourcePath);

		Assert.AreEqual(Path.GetFullPath(projectPath), result);
	}

	/// <summary>
	/// A pattern that matches nothing all the way to the filesystem root yields an empty string
	/// rather than throwing, which is what the callers branch on.
	/// </summary>
	[TestMethod]
	public void FindFileAboveReturnsEmptyWhenNothingMatches()
	{
		string result = CodeReviewCommand.FindFileAbove(workingDirectory, "*.ktsu-oaicli-no-such-extension");

		Assert.AreEqual(string.Empty, result);
	}

	/// <summary>
	/// The downward search is recursive, so sources nested under the starting directory are all
	/// collected while files of other types are left out.
	/// </summary>
	[TestMethod]
	public void FindCSCodeBelowCollectsSourcesRecursively()
	{
		string nested = Path.Combine(workingDirectory, "nested");
		_ = Directory.CreateDirectory(nested);
		File.WriteAllText(Path.Combine(workingDirectory, "Top.cs"), string.Empty);
		File.WriteAllText(Path.Combine(nested, "Deep.cs"), string.Empty);
		File.WriteAllText(Path.Combine(nested, "NotCode.txt"), string.Empty);

		string[] results = CodeReviewCommand.FindCSCodeBelow(workingDirectory);

		string[] names = [.. results.Select(path => Path.GetFileName(path.AsSpan()).ToString()).Order(StringComparer.Ordinal)];
		CollectionAssert.AreEqual(ExpectedSourceFileNames, names);
	}

	/// <summary>
	/// Build output and generated sources are not the user's code, so the downward search leaves them
	/// out rather than paying to send them to the model. A directory above the search root that
	/// happens to be called <c>bin</c> does not count.
	/// </summary>
	[TestMethod]
	public void FindCSCodeBelowSkipsBuildOutputAndGeneratedSources()
	{
		string root = Path.Combine(workingDirectory, "bin", "Project");
		string objDir = Path.Combine(root, "obj", "Debug", "net10.0");
		string binDir = Path.Combine(root, "bin", "Debug");
		string gitDir = Path.Combine(root, ".git");
		_ = Directory.CreateDirectory(objDir);
		_ = Directory.CreateDirectory(binDir);
		_ = Directory.CreateDirectory(gitDir);
		File.WriteAllText(Path.Combine(root, "Top.cs"), string.Empty);
		File.WriteAllText(Path.Combine(root, "Form.Designer.cs"), string.Empty);
		File.WriteAllText(Path.Combine(root, "Generated.g.cs"), string.Empty);
		File.WriteAllText(Path.Combine(root, "View.g.i.cs"), string.Empty);
		File.WriteAllText(Path.Combine(objDir, "Project.AssemblyInfo.cs"), string.Empty);
		File.WriteAllText(Path.Combine(objDir, "MicrosoftTestingPlatformEntryPoint.cs"), string.Empty);
		File.WriteAllText(Path.Combine(binDir, "Stray.cs"), string.Empty);
		File.WriteAllText(Path.Combine(gitDir, "Hook.cs"), string.Empty);

		string[] results = CodeReviewCommand.FindCSCodeBelow(root);

		string[] names = [.. results.Select(path => Path.GetFileName(path.AsSpan()).ToString())];
		CollectionAssert.AreEqual(OnlyHandWrittenSourceFileName, names);
	}

	/// <summary>
	/// A directory the user can't read, such as the root-owned volume a Postgres container leaves
	/// behind, holds no code the user wrote, so the downward search skips it and still collects the
	/// rest of the tree. An unreadable <c>obj</c> left by <c>sudo dotnet build</c> is never entered at
	/// all, because build output is pruned rather than walked and filtered.
	/// </summary>
	[TestMethod]
	public void FindCSCodeBelowSkipsDirectoriesItCannotRead()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Inconclusive("Unix file modes are needed to make a directory unreadable.");
			return;
		}

		string root = Path.Combine(workingDirectory, "Project");
		string volume = Path.Combine(root, "data", "pg");
		string objDir = Path.Combine(root, "obj");
		_ = Directory.CreateDirectory(volume);
		_ = Directory.CreateDirectory(objDir);
		File.WriteAllText(Path.Combine(root, "Top.cs"), string.Empty);
		File.WriteAllText(Path.Combine(volume, "Hidden.cs"), string.Empty);
		File.WriteAllText(Path.Combine(objDir, "Project.AssemblyInfo.cs"), string.Empty);

		File.SetUnixFileMode(volume, UnixFileMode.None);
		File.SetUnixFileMode(objDir, UnixFileMode.None);
		try
		{
			if (CanList(volume))
			{
				Assert.Inconclusive("Running with privileges that read a mode 000 directory, such as root.");
			}

			string[] results = CodeReviewCommand.FindCSCodeBelow(root);

			string[] names = [.. results.Select(path => Path.GetFileName(path.AsSpan()).ToString())];
			CollectionAssert.AreEqual(OnlyHandWrittenSourceFileName, names);
		}
		finally
		{
			const UnixFileMode ownerAll = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
			File.SetUnixFileMode(volume, ownerAll);
			File.SetUnixFileMode(objDir, ownerAll);
		}
	}

	/// <summary>
	/// Whether the current process can list a directory's entries.
	/// </summary>
	/// <param name="directory">The directory to try.</param>
	/// <returns><see langword="true"/> when listing it succeeds.</returns>
	private static bool CanList(string directory)
	{
		try
		{
			_ = Directory.GetFileSystemEntries(directory);
			return true;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
	}

	/// <summary>
	/// The repository layout this tool is aimed at puts the solution at the root and the project one
	/// directory below it, named after the solution. Discovery has to bridge that gap, because the
	/// upward walk from the root never sees the project file.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsFallsBackToTheDirectoryNamedAfterTheSolution()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		string projectPath = Path.Combine(projectDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsTrue(found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
	}

	/// <summary>
	/// Both files sitting in the starting directory is the simple case, and neither is reported via
	/// the fallback path.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsFindsBothInTheStartingDirectory()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		string projectPath = Path.Combine(workingDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsTrue(found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
	}

	/// <summary>
	/// <c>dotnet new sln</c> writes <c>.slnx</c> by default as of the .NET 10 SDK, and a repository
	/// with only that file is as much a solution as one with a <c>.sln</c>.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsFindsAnSlnxSolution()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.slnx");
		File.WriteAllText(solutionPath, "<Solution />\n");
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		string projectPath = Path.Combine(projectDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsTrue(found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
	}

	/// <summary>
	/// A repository part way through migrating can hold both formats side by side. The classic one is
	/// chosen so the pick does not depend on the order the file system lists them in.
	/// </summary>
	[TestMethod]
	public void FindSolutionAbovePrefersTheSlnBesideAnSlnx()
	{
		File.WriteAllText(Path.Combine(workingDirectory, "Sample.slnx"), "<Solution />\n");
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);

		Assert.AreEqual(Path.GetFullPath(solutionPath), CodeReviewCommand.FindSolutionAbove(workingDirectory));
	}

	/// <summary>
	/// Without a solution the commands cannot decide what to send, so discovery reports failure and
	/// hands back an empty solution path.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsReportsFailureWithoutASolution()
	{
		string projectPath = Path.Combine(workingDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsFalse(found);
		Assert.AreEqual(string.Empty, solutionFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
	}

	/// <summary>
	/// Many repositories keep their projects under <c>src/</c>, so there is no directory named after
	/// the solution beside it. Discovery finds the project named after the solution further down
	/// instead of failing on the missing directory.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsFindsAProjectUnderSrc()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		string projectDirectory = Path.Combine(workingDirectory, "src", "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		string projectPath = Path.Combine(projectDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsTrue(found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
	}

	/// <summary>
	/// A project whose name differs from the solution's cannot be identified, so discovery reports
	/// failure and lets the commands print their own message rather than throwing on a directory
	/// that does not exist.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsReportsFailureWhenNoProjectIsNamedAfterTheSolution()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		string projectDirectory = Path.Combine(workingDirectory, "src", "Other");
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Other.csproj"), string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsFalse(found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(string.Empty, projectFilePath);
	}

	/// <summary>
	/// A <c>&lt;SolutionName&gt;/</c> folder with no project in it, such as the <c>bin/</c> and
	/// <c>obj/</c> left after the project moved to <c>src/</c>, must not stop discovery from finding
	/// <c>src/&lt;SolutionName&gt;/&lt;SolutionName&gt;.csproj</c> (ktsu-dev/OAICLI#94).
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsLooksBelowWhenTheFolderNamedAfterTheSolutionHasNoProject()
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		_ = Directory.CreateDirectory(Path.Combine(workingDirectory, "Sample", "obj"));
		string projectDirectory = Path.Combine(workingDirectory, "src", "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		string projectPath = Path.Combine(projectDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(workingDirectory, out string solutionFilePath, out string projectFilePath);

		Assert.IsTrue(found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
		Assert.AreEqual(Path.GetFullPath(projectPath), DocumentCommand.FindDocumentProjectFilePath(workingDirectory));
	}

	/// <summary>
	/// From a solution root, a project sitting above the solution's directory belongs to something
	/// else and is never picked, whether or not the solution has a project of its own
	/// (ktsu-dev/OAICLI#94).
	/// </summary>
	/// <param name="withOwnProject">Whether the solution has <c>src/Sample/Sample.csproj</c>.</param>
	/// <param name="withEmptyNamedFolder">Whether an empty <c>Sample/</c> folder sits beside the solution.</param>
	[TestMethod]
	[DataRow(true, false)]
	[DataRow(true, true)]
	[DataRow(false, false)]
	[DataRow(false, true)]
	public void FindProjectAndSolutionFilePathsNeverPicksAProjectAboveTheSolution(bool withOwnProject, bool withEmptyNamedFolder)
	{
		File.WriteAllText(Path.Combine(workingDirectory, "Unrelated.csproj"), string.Empty);
		string repository = Path.Combine(workingDirectory, "repo");
		_ = Directory.CreateDirectory(repository);
		string solutionPath = Path.Combine(repository, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		if (withEmptyNamedFolder)
		{
			_ = Directory.CreateDirectory(Path.Combine(repository, "Sample", "docs"));
		}

		string expected = string.Empty;
		if (withOwnProject)
		{
			string projectDirectory = Path.Combine(repository, "src", "Sample");
			_ = Directory.CreateDirectory(projectDirectory);
			expected = Path.Combine(projectDirectory, "Sample.csproj");
			File.WriteAllText(expected, string.Empty);
			expected = Path.GetFullPath(expected);
		}

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(repository, out string solutionFilePath, out string projectFilePath);

		Assert.AreEqual(withOwnProject, found);
		Assert.AreEqual(Path.GetFullPath(solutionPath), solutionFilePath);
		Assert.AreEqual(expected, projectFilePath);
		Assert.AreEqual(expected, DocumentCommand.FindDocumentProjectFilePath(repository));
	}

	/// <summary>
	/// Run from inside a project below the solution, the nearest project above is still the one used.
	/// </summary>
	[TestMethod]
	public void FindProjectAndSolutionFilePathsUsesTheProjectAboveWhenItIsInsideTheSolution()
	{
		File.WriteAllText(Path.Combine(workingDirectory, "Sample.sln"), string.Empty);
		string projectDirectory = Path.Combine(workingDirectory, "src", "Other");
		string deeper = Path.Combine(projectDirectory, "Models");
		_ = Directory.CreateDirectory(deeper);
		string projectPath = Path.Combine(projectDirectory, "Other.csproj");
		File.WriteAllText(projectPath, string.Empty);

		bool found = CodeReviewCommand.FindProjectAndSolutionFilePaths(deeper, out _, out string projectFilePath);

		Assert.IsTrue(found);
		Assert.AreEqual(Path.GetFullPath(projectPath), projectFilePath);
	}

	/// <summary>
	/// Two projects named after the solution would make any pick a guess, so neither is chosen.
	/// </summary>
	[TestMethod]
	public void FindProjectNamedAfterSolutionBelowRefusesToGuessBetweenTwoMatches()
	{
		_ = Directory.CreateDirectory(Path.Combine(workingDirectory, "src", "Sample"));
		_ = Directory.CreateDirectory(Path.Combine(workingDirectory, "legacy", "Sample"));
		File.WriteAllText(Path.Combine(workingDirectory, "src", "Sample", "Sample.csproj"), string.Empty);
		File.WriteAllText(Path.Combine(workingDirectory, "legacy", "Sample", "Sample.csproj"), string.Empty);

		string result = CodeReviewCommand.FindProjectNamedAfterSolutionBelow(workingDirectory, "Sample");

		Assert.AreEqual(string.Empty, result);
	}

	/// <summary>
	/// The upward walk starts from the nearest directory that exists, rather than throwing when the
	/// starting directory is a guess that turned out not to exist.
	/// </summary>
	[TestMethod]
	public void FindFileAboveStartsFromTheNearestExistingDirectory()
	{
		string projectPath = Path.Combine(workingDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, string.Empty);

		string result = CodeReviewCommand.FindCSProjAbove(Path.Combine(workingDirectory, "Missing", "Deeper"));

		Assert.AreEqual(Path.GetFullPath(projectPath), result);
	}

	/// <summary>
	/// A solution with two projects: the ordinary case, and the one the old insertion could not
	/// survive. CRLF throughout, as a solution file written by Visual Studio is.
	/// </summary>
	/// <summary>
	/// <see cref="TwoProjectSolution"/> with its first project being <c>Sample</c>, the project the
	/// end-to-end <see cref="TestCommand"/> tests run against, since <c>test</c> refuses a solution
	/// that does not list the project.
	/// </summary>
	private static readonly string SampleAndLibSolution = TwoProjectSolution.Replace("\"App\", \"App\\App.csproj\"", "\"Sample\", \"Sample\\Sample.csproj\"", StringComparison.Ordinal);

	private const string TwoProjectSolution =
		"Microsoft Visual Studio Solution File, Format Version 12.00\r\n" +
		"Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App\", \"App\\App.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\r\n" +
		"EndProject\r\n" +
		"Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Lib\", \"Lib\\Lib.csproj\", \"{22222222-2222-2222-2222-222222222222}\"\r\n" +
		"EndProject\r\n" +
		"Global\r\n" +
		"\tGlobalSection(SolutionProperties) = preSolution\r\n" +
		"\t\tHideSolutionNode = FALSE\r\n" +
		"\tEndGlobalSection\r\n" +
		"EndGlobal\r\n";

	/// <summary>
	/// The entry to add, in the Unix-newline form the caller passes.
	/// </summary>
	private const string NewProjectEntry =
		"Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App.Test\", \"App.Test\\App.Test.csproj\", \"{33333333-3333-3333-3333-333333333333}\"\nEndProject";

	/// <summary>
	/// The entry must land once, however many projects the solution already has. Inserting it after
	/// every existing EndProject gave each copy the same GUID, which neither Visual Studio nor
	/// <c>dotnet sln</c> will load.
	/// </summary>
	[TestMethod]
	public void InsertProjectEntryAddsTheEntryExactlyOnce()
	{
		string result = CodeReviewCommand.InsertProjectEntry(TwoProjectSolution, NewProjectEntry);

		Assert.AreEqual(1, CountOccurrences(result, "App.Test\\App.Test.csproj"));
		Assert.AreEqual(1, CountOccurrences(result, "{33333333-3333-3333-3333-333333333333}"));
	}

	/// <summary>
	/// Every project must still be terminated afterwards. The old insertion consumed each existing
	/// EndProject as the text it replaced, leaving the projects ahead of it unterminated.
	/// </summary>
	[TestMethod]
	public void InsertProjectEntryKeepsEveryExistingProjectTerminated()
	{
		string result = CodeReviewCommand.InsertProjectEntry(TwoProjectSolution, NewProjectEntry);

		Assert.AreEqual(3, CountOccurrences(result, "Project(\""), "Two existing projects plus the new one.");
		Assert.AreEqual(3, CountLines(result, "EndProject"), "One terminator per project.");
	}

	/// <summary>
	/// A solution folder's nested-project section must come through untouched. "EndProject" is a
	/// prefix of "EndProjectSection", so replacing the former rewrote the latter as well.
	/// </summary>
	[TestMethod]
	public void InsertProjectEntryLeavesNestedProjectSectionsIntact()
	{
		string withSection =
			"Microsoft Visual Studio Solution File, Format Version 12.00\r\n" +
			"Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"Solution Items\", \"Solution Items\", \"{44444444-4444-4444-4444-444444444444}\"\r\n" +
			"\tProjectSection(SolutionItems) = preProject\r\n" +
			"\t\tREADME.md = README.md\r\n" +
			"\tEndProjectSection\r\n" +
			"EndProject\r\n" +
			"Global\r\n" +
			"EndGlobal\r\n";

		string result = CodeReviewCommand.InsertProjectEntry(withSection, NewProjectEntry);

		// The section markers survive even a blanket replace, so the count is what discriminates:
		// "EndProject" occurs twice in this fixture -- once inside "EndProjectSection" -- and a
		// replace of both inserts the entry twice, once of them splitting the section apart.
		Assert.AreEqual(2, CountOccurrences(result, "Project(\""), "The solution folder plus the new project.");
		Assert.AreEqual(1, CountLines(result, "ProjectSection(SolutionItems) = preProject"));
		Assert.AreEqual(1, CountLines(result, "EndProjectSection"));
		Assert.AreEqual(2, CountLines(result, "EndProject"), "One terminator for the folder, one for the new project.");
		Assert.Contains("\t\tREADME.md = README.md", result);
	}

	/// <summary>
	/// The entry belongs in the project list, which ends where the global section starts.
	/// </summary>
	[TestMethod]
	public void InsertProjectEntryPutsTheEntryBeforeTheGlobalSection()
	{
		string result = CodeReviewCommand.InsertProjectEntry(TwoProjectSolution, NewProjectEntry);

		int entryIndex = result.IndexOf("App.Test", StringComparison.Ordinal);
		int globalIndex = result.IndexOf("\r\nGlobal\r\n", StringComparison.Ordinal);

		Assert.IsGreaterThan(-1, entryIndex);
		Assert.IsGreaterThan(-1, globalIndex);
		Assert.IsLessThan(globalIndex, entryIndex, "The new project must be declared before the global section.");
	}

	/// <summary>
	/// A solution with no global section has nothing to sit in front of, so the entry goes last. Both
	/// trailing-newline shapes are checked, since the entry has to start on a line of its own either
	/// way.
	/// </summary>
	[TestMethod]
	public void InsertProjectEntryAppendsWhenThereIsNoGlobalSection()
	{
		const string withoutGlobal =
			"Microsoft Visual Studio Solution File, Format Version 12.00\r\n" +
			"Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App\", \"App\\App.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\r\n" +
			"EndProject\r\n";

		string terminated = CodeReviewCommand.InsertProjectEntry(withoutGlobal, NewProjectEntry);
		string unterminated = CodeReviewCommand.InsertProjectEntry(withoutGlobal.TrimEnd('\r', '\n'), NewProjectEntry);

		Assert.StartsWith(withoutGlobal, terminated, "The existing content should be left as it was, with the entry added after it.");
		Assert.AreEqual(2, CountLines(terminated, "EndProject"), "The existing project plus the new one.");
		Assert.AreEqual(2, CountLines(unterminated, "EndProject"), "A missing final newline must not run the two entries together.");
	}

	/// <summary>
	/// The whole of <see cref="TestCommand"/>'s setup against a real solution on disk. The layout it
	/// expects is a solution at the root with the project one directory below, named after it. This is
	/// the path the corruption actually reached, so it is worth covering end to end rather than only
	/// through the helper.
	/// </summary>
	[TestMethod]
	public void TestCommandSetupAddsTheTestProjectToTheSolutionOnce()
	{
		// Arrange
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, SampleAndLibSolution);
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");

		// Act -- setup discovers from the current directory, so it has to be moved and put back
		string originalDirectory = Directory.GetCurrentDirectory();
		try
		{
			Directory.SetCurrentDirectory(workingDirectory);
			new TestCommand().Setup(new CodeReviewCommand.Settings());
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		// Assert -- one new entry, and every project still terminated
		string updated = File.ReadAllText(solutionPath);
		Assert.AreEqual(1, CountOccurrences(updated, "Sample.Test\\Sample.Test.csproj"), "The entry must be added exactly once.");
		Assert.AreEqual(3, CountOccurrences(updated, "Project(\""), "The two existing projects plus the new one.");
		Assert.AreEqual(3, CountLines(updated, "EndProject"), "One terminator per project.");
		Assert.IsTrue(File.Exists(Path.Combine(workingDirectory, "Sample.Test", "Sample.Test.csproj")), "The test project itself should have been written.");
	}

	/// <summary>
	/// The request <see cref="TestCommand"/> builds for a real solution on disk carries the test
	/// instructions, so the rules checked in <c>TestCommandPromptTests</c> are the ones actually sent.
	/// </summary>
	[TestMethod]
	public void TestCommandTaskRequestSendsTheTestInstructions()
	{
		// Arrange
		File.WriteAllText(Path.Combine(workingDirectory, "Sample.sln"), SampleAndLibSolution);
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");

		// Act -- the request discovers from the current directory, so it has to be moved and put back
		string originalDirectory = Directory.GetCurrentDirectory();
		Request request;
		try
		{
			Directory.SetCurrentDirectory(workingDirectory);
			request = new TestCommand().TaskRequest;
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		// Assert
		Assert.AreEqual(TestCommand.TestTaskDescription, request.Description);
	}

	/// <summary>
	/// The request <see cref="TestCommand"/> sends names every file relative to the solution, with
	/// <c>/</c> separators, so the user's home directory layout never leaves the machine (#109).
	/// </summary>
	[TestMethod]
	public void TestCommandTaskRequestSendsPathsRelativeToTheSolution()
	{
		// Arrange
		File.WriteAllText(Path.Combine(workingDirectory, "Sample.sln"), SampleAndLibSolution);
		File.WriteAllText(Path.Combine(workingDirectory, ".editorconfig"), "root = true\r\n");
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");
		File.WriteAllText(Path.Combine(projectDirectory, "Class1.cs"), "namespace Sample;\r\n\r\npublic class Class1;\r\n");

		// Act -- the request discovers from the current directory, so it has to be moved and put back
		string originalDirectory = Directory.GetCurrentDirectory();
		Request request;
		try
		{
			Directory.SetCurrentDirectory(workingDirectory);
			request = new TestCommand().TaskRequest;
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		// Assert
		string[] paths = [.. request.Files.Select(file => file.FilePath).Order(StringComparer.Ordinal)];
		Assert.AreEqual(".editorconfig|Sample/Class1.cs", string.Join('|', paths));
		Assert.IsFalse(request.Files.Any(file => Path.IsPathRooted(file.FilePath)), "No file path in the request may be rooted.");
	}

	/// <summary>
	/// The request <see cref="DocumentCommand"/> sends names every file relative to the project, with
	/// <c>/</c> separators, so the user's home directory layout never leaves the machine (#109).
	/// </summary>
	[TestMethod]
	public void DocumentCommandTaskRequestSendsPathsRelativeToTheProject()
	{
		// Arrange
		string projectDirectory = Path.Combine(workingDirectory, "Solo");
		string sourceDirectory = Path.Combine(projectDirectory, "Models");
		_ = Directory.CreateDirectory(sourceDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Solo.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");
		File.WriteAllText(Path.Combine(sourceDirectory, "Thing.cs"), "namespace Solo;\r\n\r\npublic class Thing;\r\n");

		// Act -- the request discovers from the current directory, so it has to be moved and put back
		string originalDirectory = Directory.GetCurrentDirectory();
		Request request;
		try
		{
			Directory.SetCurrentDirectory(projectDirectory);
			request = new DocumentCommand().TaskRequest;
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		// Assert
		Assert.AreEqual(1, request.Files.Count);
		Assert.AreEqual("Models/Thing.cs", request.Files[0].FilePath);
	}

	/// <summary>
	/// <see cref="DocumentCommand"/> only documents the files below the project, so a standalone
	/// project with no solution anywhere above it must still produce a request for its sources.
	/// </summary>
	[TestMethod]
	public void DocumentCommandTaskRequestWorksForAStandaloneProject()
	{
		// Arrange -- a project with no solution at or above it
		string projectDirectory = Path.Combine(workingDirectory, "Solo");
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Solo.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");
		string sourcePath = Path.Combine(projectDirectory, "Class1.cs");
		File.WriteAllText(sourcePath, "namespace Solo;\r\n\r\npublic class Class1;\r\n");

		// Act -- the request discovers from the current directory, so it has to be moved and put back
		string originalDirectory = Directory.GetCurrentDirectory();
		Request request;
		try
		{
			Directory.SetCurrentDirectory(projectDirectory);
			request = new DocumentCommand().TaskRequest;
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		// Assert
		Assert.AreEqual(1, request.Files.Count);
		Assert.AreEqual("Class1.cs", Path.GetFileName(request.Files[0].FilePath));
	}

	/// <summary>
	/// Run from a solution root, where no project sits at or above the directory, <c>document</c>
	/// still finds the project named after the solution.
	/// </summary>
	[TestMethod]
	public void FindDocumentProjectFilePathFallsBackToTheSolutionsProject()
	{
		File.WriteAllText(Path.Combine(workingDirectory, "Sample.sln"), TwoProjectSolution);
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		string projectPath = Path.Combine(projectDirectory, "Sample.csproj");
		File.WriteAllText(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");

		string result = DocumentCommand.FindDocumentProjectFilePath(workingDirectory);

		Assert.AreEqual(Path.GetFullPath(projectPath), Path.GetFullPath(result));
	}

	/// <summary>
	/// With neither a project nor a solution anywhere above it, the lookup reports nothing found rather
	/// than throwing, so the command can say what is missing.
	/// </summary>
	[TestMethod]
	public void FindDocumentProjectFilePathReturnsEmptyWhenThereIsNoProject()
	{
		string result = DocumentCommand.FindDocumentProjectFilePath(workingDirectory);

		Assert.AreEqual(string.Empty, result);
	}

	/// <summary>
	/// The edit must not leave the file carrying two newline conventions at once.
	/// </summary>
	[TestMethod]
	public void InsertProjectEntryKeepsTheSolutionsLineEndings()
	{
		string crlf = CodeReviewCommand.InsertProjectEntry(TwoProjectSolution, NewProjectEntry);
		string lf = CodeReviewCommand.InsertProjectEntry(TwoProjectSolution.Replace("\r\n", "\n", StringComparison.Ordinal), NewProjectEntry);

		Assert.AreEqual(CountOccurrences(crlf, "\n"), CountOccurrences(crlf, "\r\n"), "A CRLF solution should gain no lone newline.");
		Assert.AreEqual(0, CountOccurrences(lf, "\r"), "An LF solution should gain no carriage return.");
	}

	/// <summary>
	/// A solution that declares configurations and maps its one project onto them, as Visual Studio
	/// and <c>dotnet new sln</c> write it.
	/// </summary>
	private const string ConfiguredSolution =
		"Microsoft Visual Studio Solution File, Format Version 12.00\r\n" +
		"Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Sample\", \"Sample\\Sample.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\r\n" +
		"EndProject\r\n" +
		"Global\r\n" +
		"\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n" +
		"\t\tDebug|Any CPU = Debug|Any CPU\r\n" +
		"\t\tRelease|Any CPU = Release|Any CPU\r\n" +
		"\tEndGlobalSection\r\n" +
		"\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n" +
		"\t\t{11111111-1111-1111-1111-111111111111}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\r\n" +
		"\t\t{11111111-1111-1111-1111-111111111111}.Debug|Any CPU.Build.0 = Debug|Any CPU\r\n" +
		"\t\t{11111111-1111-1111-1111-111111111111}.Release|Any CPU.ActiveCfg = Release|Any CPU\r\n" +
		"\t\t{11111111-1111-1111-1111-111111111111}.Release|Any CPU.Build.0 = Release|Any CPU\r\n" +
		"\tEndGlobalSection\r\n" +
		"EndGlobal\r\n";

	/// <summary>
	/// Runs <see cref="TestCommand"/>'s setup against a solution on disk laid out as it expects: the
	/// solution at the root and a <c>Sample</c> project one directory below it.
	/// </summary>
	/// <param name="solutionContent">The solution file to start from.</param>
	/// <returns>The solution file's content after setup.</returns>
	private string RunTestCommandSetup(string solutionContent)
	{
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, solutionContent);
		string projectDirectory = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\r\n");

		string originalDirectory = Directory.GetCurrentDirectory();
		try
		{
			Directory.SetCurrentDirectory(workingDirectory);
			new TestCommand().Setup(new CodeReviewCommand.Settings());
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		return File.ReadAllText(solutionPath);
	}

	/// <summary>
	/// Reads the GUID a solution gives the generated <c>Sample.Test</c> project.
	/// </summary>
	/// <param name="solutionContent">The solution file's content.</param>
	/// <returns>The quoted GUID from the project's entry, braces included.</returns>
	private static string TestProjectGuid(string solutionContent)
	{
		string entry = solutionContent.Split('\n').Single(line => line.Contains("\"Sample.Test\\Sample.Test.csproj\"", StringComparison.Ordinal));
		return entry.Split(',')[2].Trim().Trim('"');
	}

	/// <summary>
	/// The project GUID must carry one pair of braces. <c>ToString("B")</c> already adds them, and
	/// wrapping it in another pair wrote <c>{{...}}</c>, which is not a GUID at all.
	/// </summary>
	[TestMethod]
	public void TestCommandSetupWritesAProjectGuidWithOnePairOfBraces()
	{
		string updated = RunTestCommandSetup(ConfiguredSolution);

		string guid = TestProjectGuid(updated);
		Assert.IsTrue(Guid.TryParseExact(guid, "B", out _), $"Expected a braced GUID, got {guid}.");
	}

	/// <summary>
	/// A project the solution does not map onto a configuration is listed but never built, so a
	/// solution build or <c>dotnet test</c> skipped the generated tests without a word.
	/// </summary>
	[TestMethod]
	public void TestCommandSetupMapsTheTestProjectOntoEverySolutionConfiguration()
	{
		string updated = RunTestCommandSetup(ConfiguredSolution);

		string guid = TestProjectGuid(updated);
		Assert.AreEqual(1, CountLines(updated, $"{guid}.Debug|Any CPU.ActiveCfg = Debug|Any CPU"));
		Assert.AreEqual(1, CountLines(updated, $"{guid}.Debug|Any CPU.Build.0 = Debug|Any CPU"));
		Assert.AreEqual(1, CountLines(updated, $"{guid}.Release|Any CPU.ActiveCfg = Release|Any CPU"));
		Assert.AreEqual(1, CountLines(updated, $"{guid}.Release|Any CPU.Build.0 = Release|Any CPU"));
		Assert.AreEqual(1, CountLines(updated, "GlobalSection(ProjectConfigurationPlatforms) = postSolution"));
		Assert.AreEqual(CountOccurrences(updated, "\n"), CountOccurrences(updated, "\r\n"), "A CRLF solution should gain no lone newline.");
	}

	/// <summary>
	/// A solution whose projects have not been mapped yet has no project configuration section, so
	/// one has to be started for the new project.
	/// </summary>
	[TestMethod]
	public void AddProjectConfigurationsStartsTheSectionWhenThereIsNone()
	{
		string withoutProjectSection =
			"Global\n" +
			"\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\n" +
			"\t\tDebug|x64 = Debug|x64\n" +
			"\tEndGlobalSection\n" +
			"EndGlobal\n";

		string result = CodeReviewCommand.AddProjectConfigurations(withoutProjectSection, "{33333333-3333-3333-3333-333333333333}");

		string[] lines = [.. result.Split('\n').Select(line => line.Trim())];
		int header = Array.IndexOf(lines, "GlobalSection(ProjectConfigurationPlatforms) = postSolution");
		Assert.IsGreaterThan(Array.IndexOf(lines, "EndGlobalSection"), header, "The section belongs after the solution's own configurations.");
		Assert.AreEqual("{33333333-3333-3333-3333-333333333333}.Debug|x64.ActiveCfg = Debug|Any CPU", lines[header + 1]);
		Assert.AreEqual("{33333333-3333-3333-3333-333333333333}.Debug|x64.Build.0 = Debug|Any CPU", lines[header + 2]);
		Assert.AreEqual("EndGlobalSection", lines[header + 3]);
	}

	/// <summary>
	/// A sibling whose name merely starts with the test project's, such as <c>Sample.Tests</c>, is
	/// not the test project. The old substring check took it for one and skipped the entry, while
	/// still writing the project to disk.
	/// </summary>
	[TestMethod]
	public void TestCommandSetupAddsTheTestProjectBesideASiblingWithALongerName()
	{
		string withTests = ConfiguredSolution.Replace(
			"EndProject\r\nGlobal",
			"EndProject\r\nProject(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Sample.Tests\", \"Sample.Tests\\Sample.Tests.csproj\", \"{22222222-2222-2222-2222-222222222222}\"\r\nEndProject\r\nGlobal",
			StringComparison.Ordinal);

		string updated = RunTestCommandSetup(withTests);

		Assert.AreEqual(1, CountOccurrences(updated, "\"Sample.Test\\Sample.Test.csproj\""));
		Assert.AreEqual(1, CountOccurrences(updated, "\"Sample.Tests\\Sample.Tests.csproj\""));
	}

	/// <summary>
	/// Running setup twice must not add the project, or its configurations, a second time.
	/// </summary>
	[TestMethod]
	public void TestCommandSetupIsIdempotentForAConfiguredSolution()
	{
		string once = RunTestCommandSetup(ConfiguredSolution);
		string twice = RunTestCommandSetup(once);

		Assert.AreEqual(once, twice);
	}

	/// <summary>
	/// Counts the lines that are exactly the given text, ignoring indentation. Substring counting
	/// will not do here, because "EndProject" is a prefix of "EndProjectSection".
	/// </summary>
	/// <param name="content">The content to search.</param>
	/// <param name="line">The line to count.</param>
	/// <returns>The number of matching lines.</returns>
	private static int CountLines(string content, string line) =>
		content.Split('\n').Count(candidate => candidate.Trim() == line);

	/// <summary>
	/// Counts non-overlapping occurrences of a substring.
	/// </summary>
	/// <param name="content">The content to search.</param>
	/// <param name="value">The substring to count.</param>
	/// <returns>The number of occurrences.</returns>
	private static int CountOccurrences(string content, string value)
	{
		int count = 0;
		int index = content.IndexOf(value, StringComparison.Ordinal);
		while (index >= 0)
		{
			count++;
			index = content.IndexOf(value, index + value.Length, StringComparison.Ordinal);
		}

		return count;
	}
	/// <summary>
	/// Lays out the workspace from ktsu-dev/OAICLI#108: an aggregate <c>All.sln</c> that lists nothing,
	/// a repository <c>Foo</c> with no solution of its own, and an unrelated repository beside it.
	/// </summary>
	/// <returns>The <c>Foo</c> directory and the workspace solution's path.</returns>
	private (string FooDirectory, string WorkspaceSolution) WriteWorkspaceAboveARepository()
	{
		string workspaceSolution = Path.Combine(workingDirectory, "All.sln");
		File.WriteAllText(workspaceSolution, "Microsoft Visual Studio Solution File, Format Version 12.00\nGlobal\nEndGlobal\n");
		string fooDirectory = Path.Combine(workingDirectory, "Foo");
		_ = Directory.CreateDirectory(fooDirectory);
		File.WriteAllText(Path.Combine(fooDirectory, "Foo.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
		File.WriteAllText(Path.Combine(fooDirectory, "Foo.cs"), "namespace Foo;\n");
		string otherRepository = Path.Combine(workingDirectory, "OtherRepo");
		_ = Directory.CreateDirectory(otherRepository);
		File.WriteAllText(Path.Combine(otherRepository, "Secret.cs"), "namespace Other;\n");
		return (fooDirectory, workspaceSolution);
	}

	/// <summary>
	/// A workspace solution above a project it does not list must not make <c>oai test</c> gather the
	/// unrelated code beside the project, or add a test project to that solution.
	/// </summary>
	[TestMethod]
	public void TestCommandRefusesAWorkspaceSolutionThatDoesNotListTheProject()
	{
		(string fooDirectory, string workspaceSolution) = WriteWorkspaceAboveARepository();
		string solutionBefore = File.ReadAllText(workspaceSolution);

		string originalDirectory = Directory.GetCurrentDirectory();
		InvalidOperationException requestRefusal;
		try
		{
			Directory.SetCurrentDirectory(fooDirectory);
			requestRefusal = Assert.ThrowsExactly<InvalidOperationException>(() => new TestCommand().TaskRequest);
		}
		finally
		{
			Directory.SetCurrentDirectory(originalDirectory);
		}

		InvalidOperationException scaffoldRefusal = Assert.ThrowsExactly<InvalidOperationException>(() => TestCommand.ScaffoldTestProject(fooDirectory));

		Assert.AreEqual("Foo is not in All.sln.", requestRefusal.Message);
		Assert.AreEqual("Foo is not in All.sln.", scaffoldRefusal.Message);
		Assert.AreEqual(solutionBefore, File.ReadAllText(workspaceSolution), "The workspace solution must be left untouched.");
		Assert.IsFalse(Directory.Exists(Path.Combine(workingDirectory, "Foo.Test")), "No test project may be written outside the repository.");
	}

	/// <summary>
	/// The upward searches stop at the repository root, so a solution or project in the workspace
	/// above it is never found.
	/// </summary>
	[TestMethod]
	public void FindSolutionAndProjectAboveStopAtTheRepositoryRoot()
	{
		(string fooDirectory, _) = WriteWorkspaceAboveARepository();
		File.Delete(Path.Combine(fooDirectory, "Foo.csproj"));
		File.WriteAllText(Path.Combine(workingDirectory, "Workspace.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
		_ = Directory.CreateDirectory(Path.Combine(fooDirectory, ".git"));
		string nested = Path.Combine(fooDirectory, "src");
		_ = Directory.CreateDirectory(nested);

		Assert.AreEqual(string.Empty, CodeReviewCommand.FindSolutionAbove(nested));
		Assert.AreEqual(string.Empty, CodeReviewCommand.FindCSProjAbove(nested));
	}

	/// <summary>
	/// A worktree or submodule marks its root with a <c>.git</c> file, which bounds the search too.
	/// </summary>
	[TestMethod]
	public void FindSolutionAboveStopsAtAGitFile()
	{
		(string fooDirectory, _) = WriteWorkspaceAboveARepository();
		File.WriteAllText(Path.Combine(fooDirectory, ".git"), "gitdir: ../.git/worktrees/Foo\n");

		Assert.AreEqual(string.Empty, CodeReviewCommand.FindSolutionAbove(fooDirectory));
	}

	/// <summary>
	/// The repository root itself is still searched, so a solution at the root is found from below it.
	/// </summary>
	[TestMethod]
	public void FindSolutionAboveStillSearchesTheRepositoryRoot()
	{
		_ = Directory.CreateDirectory(Path.Combine(workingDirectory, ".git"));
		string solutionPath = Path.Combine(workingDirectory, "Sample.sln");
		File.WriteAllText(solutionPath, string.Empty);
		string nested = Path.Combine(workingDirectory, "Sample");
		_ = Directory.CreateDirectory(nested);

		Assert.AreEqual(Path.GetFullPath(solutionPath), CodeReviewCommand.FindSolutionAbove(nested));
	}

	/// <summary>
	/// Membership is read from both solution formats, whichever separator the paths were written with,
	/// including an <c>.slnx</c> project nested in a solution folder.
	/// </summary>
	/// <param name="solutionFileName">The solution's file name.</param>
	/// <param name="content">The solution's content.</param>
	/// <param name="expected">Whether it lists <c>src/Sample/Sample.csproj</c>.</param>
	[TestMethod]
	[DataRow("Sample.sln", "Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Sample\", \"src\\Sample\\Sample.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n", true)]
	[DataRow("Sample.sln", "Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Sample\", \"src/Sample/Sample.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n", true)]
	[DataRow("Sample.sln", "Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Other\", \"src\\Other\\Other.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n", false)]
	[DataRow("Sample.sln", "Microsoft Visual Studio Solution File, Format Version 12.00\nGlobal\nEndGlobal\n", false)]
	[DataRow("Sample.slnx", "<Solution>\n  <Folder Name=\"/src/\">\n    <Project Path=\"src\\Sample\\Sample.csproj\" />\n  </Folder>\n</Solution>\n", true)]
	[DataRow("Sample.slnx", "<Solution>\n  <Project Path=\"src/Other/Other.csproj\" />\n</Solution>\n", false)]
	[DataRow("Sample.slnx", "not xml", false)]
	public void SolutionContainsProjectReadsBothFormats(string solutionFileName, string content, bool expected)
	{
		string solutionPath = Path.Combine(workingDirectory, solutionFileName);
		File.WriteAllText(solutionPath, content);
		string projectPath = Path.Combine(workingDirectory, "src", "Sample", "Sample.csproj");

		Assert.AreEqual(expected, CodeReviewCommand.SolutionContainsProject(solutionPath, projectPath));
	}
}
