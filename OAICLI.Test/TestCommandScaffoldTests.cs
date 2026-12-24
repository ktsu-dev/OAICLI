// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.OAICLI.Test;

using System.Net;
using System.Xml.Linq;

/// <summary>
/// Covers what <c>oai test</c> writes into the user's solution and when: nothing until the request
/// has succeeded, and then a test project that builds.
/// </summary>
[TestClass]
public sealed class TestCommandScaffoldTests
{
	/// <summary>
	/// A plain project under test that targets <c>net8.0</c>.
	/// </summary>
	private const string NetEightProject = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

	/// <summary>
	/// The projects an <c>.slnx</c> listing only the project under test should list once scaffolded.
	/// </summary>
	private static readonly string[] SlnxProjectsAfterScaffolding = ["Sample/Sample.csproj", "Sample.Test/Sample.Test.csproj"];

	/// <summary>
	/// A scratch solution directory unique to the running test, removed during cleanup.
	/// </summary>
	private string solutionDirectory = string.Empty;

	/// <summary>
	/// Creates the scratch directory each test builds its solution inside.
	/// </summary>
	[TestInitialize]
	public void TestInitialize()
	{
		solutionDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
		_ = Directory.CreateDirectory(solutionDirectory);
	}

	/// <summary>
	/// Removes the scratch directory so the tests stay self contained.
	/// </summary>
	[TestCleanup]
	public void TestCleanup()
	{
		if (Directory.Exists(solutionDirectory))
		{
			Directory.Delete(solutionDirectory, recursive: true);
		}
	}

	/// <summary>
	/// A rejected request has nothing to apply, so the command's changes must not be written.
	/// </summary>
	[TestMethod]
	public void RunDoesNotApplyTheResultWhenTheRequestFails()
	{
		bool applied = false;

		int exitCode = CodeReviewCommand.Run(
			() => throw new HttpRequestException("Unauthorized", inner: null, HttpStatusCode.Unauthorized),
			() => applied = true);

		Assert.AreEqual(CodeReviewCommand.RequestFailedExitCode, exitCode);
		Assert.IsFalse(applied, "The result was applied although the request failed");
	}

	/// <summary>
	/// A successful request is what the changes wait for.
	/// </summary>
	[TestMethod]
	public void RunAppliesTheResultAfterASuccessfulRequest()
	{
		bool applied = false;

		int exitCode = CodeReviewCommand.Run(() => "{}", () => applied = true);

		Assert.AreEqual(0, exitCode);
		Assert.IsTrue(applied, "The result was not applied after a successful request");
	}

	/// <summary>
	/// The scaffolded project names a versioned MSTest.Sdk, the framework of the project under test,
	/// a reference to it, and the MSTest namespace the scaffolded <c>[TestClass]</c> needs, so the
	/// solution still builds once it is added.
	/// </summary>
	[TestMethod]
	public void ScaffoldTestProjectWritesAProjectThatCanBuild()
	{
		WriteSolution("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");

		TestCommand.ScaffoldTestProject(solutionDirectory);

		string content = ReadTestProject();
		StringAssert.Contains(content, $"<Project Sdk=\"MSTest.Sdk/{TestCommand.MSTestSdkVersion}\">");
		StringAssert.Contains(content, "<TargetFramework>net8.0</TargetFramework>");
		StringAssert.Contains(content, "<ProjectReference Include=\"..\\Sample\\Sample.csproj\" />");
		StringAssert.Contains(content, "<Using Include=\"Microsoft.VisualStudio.TestTools.UnitTesting\" />");
	}

	/// <summary>
	/// MSTest.Sdk 4 runs on Microsoft.Testing.Platform, which the .NET 10 SDK refuses to run in
	/// <c>dotnet test</c>'s default VSTest mode. Unless the solution's <c>global.json</c> already selects
	/// Microsoft.Testing.Platform, the scaffold opts back into VSTest so <c>dotnet test</c> on the
	/// solution keeps working. The user's <c>global.json</c> is never rewritten.
	/// </summary>
	/// <param name="globalJson">The solution's <c>global.json</c>, or an empty string for none.</param>
	/// <param name="expectUseVSTest">Whether the scaffold should set <c>UseVSTest</c>.</param>
	[TestMethod]
	[DataRow("", true, DisplayName = "No global.json")]
	[DataRow("""{ "sdk": { "version": "10.0.100" } }""", true, DisplayName = "global.json without a test runner")]
	[DataRow("""{ "test": { "runner": "VSTest" } }""", true, DisplayName = "global.json selecting VSTest")]
	[DataRow("""{ "msbuild-sdks": { "MSTest.Sdk": "4.3.3" }, "test": { "runner": "Microsoft.Testing.Platform" } }""", false, DisplayName = "global.json selecting Microsoft.Testing.Platform")]
	[DataRow("{\n  // pinned for CI\n  \"test\": { \"runner\": \"Microsoft.Testing.Platform\", },\n}", false, DisplayName = "Commented global.json selecting Microsoft.Testing.Platform")]
	[DataRow("{ not json", true, DisplayName = "Unreadable global.json")]
	public void ScaffoldTestProjectOptsIntoVSTestUnlessGlobalJsonSelectsMicrosoftTestingPlatform(string globalJson, bool expectUseVSTest)
	{
		WriteSolution("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
		string globalJsonPath = Path.Combine(solutionDirectory, "global.json");
		if (!string.IsNullOrEmpty(globalJson))
		{
			File.WriteAllText(globalJsonPath, globalJson);
		}

		TestCommand.ScaffoldTestProject(solutionDirectory);

		Assert.AreEqual(expectUseVSTest, ReadTestProject().Contains("<UseVSTest>true</UseVSTest>", StringComparison.Ordinal));
		if (!string.IsNullOrEmpty(globalJson))
		{
			Assert.AreEqual(globalJson, File.ReadAllText(globalJsonPath));
		}
	}

	/// <summary>
	/// A .NET Framework test project compiles as C# 7.3 by default, which can't build the scaffold's
	/// global using or the test file's file-scoped namespace, so it gets the latest language version.
	/// A .NET test project keeps its framework's default, which the instructions are written for.
	/// </summary>
	/// <param name="frameworks">The project under test's <c>TargetFrameworks</c>.</param>
	/// <param name="expectLangVersion">Whether the scaffold should set <c>LangVersion</c>.</param>
	[TestMethod]
	[DataRow("net472", true, DisplayName = ".NET Framework only")]
	[DataRow("net48;net8.0", false, DisplayName = ".NET Framework beside .NET")]
	[DataRow("net8.0", false, DisplayName = ".NET only")]
	public void ScaffoldTestProjectRaisesTheLanguageVersionOnlyForNetFramework(string frameworks, bool expectLangVersion)
	{
		WriteSolution($"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFrameworks>{frameworks}</TargetFrameworks>\n  </PropertyGroup>\n</Project>\n");

		TestCommand.ScaffoldTestProject(solutionDirectory);

		Assert.AreEqual(expectLangVersion, ReadTestProject().Contains("<LangVersion>latest</LangVersion>", StringComparison.Ordinal));
	}

	/// <summary>
	/// A <c>global.json</c> that already pins MSTest.Sdk decides the version, so the project names the
	/// SDK without one rather than asking for a second version beside the pin.
	/// </summary>
	[TestMethod]
	public void ScaffoldTestProjectDefersToAPinnedMSTestSdk()
	{
		WriteSolution("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
		File.WriteAllText(Path.Combine(solutionDirectory, "global.json"), """{ "msbuild-sdks": { "MSTest.Sdk": "4.3.3" } }""");

		TestCommand.ScaffoldTestProject(solutionDirectory);

		StringAssert.Contains(ReadTestProject(), "<Project Sdk=\"MSTest.Sdk\">");
	}

	/// <summary>
	/// The test project targets the first framework the project under test declares, unless that is a
	/// <c>netstandard</c> one or there is none, in which case it targets the running framework. A .NET
	/// (Core) framework below <c>net8.0</c>, which MSTest 4 cannot run, gives way to a newer declared
	/// one or is raised to <c>net8.0</c>.
	/// </summary>
	/// <param name="projectContent">The project under test's file content.</param>
	/// <param name="expected">The framework expected, or an empty string for the running one.</param>
	[TestMethod]
	[DataRow("<TargetFramework>net8.0</TargetFramework>", "net8.0", DisplayName = "Single framework")]
	[DataRow("<TargetFrameworks>net9.0;net8.0</TargetFrameworks>", "net9.0", DisplayName = "First of several")]
	[DataRow("<TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks>", "net8.0", DisplayName = "Skips netstandard")]
	[DataRow("<TargetFramework>netstandard2.1</TargetFramework>", "", DisplayName = "Only netstandard")]
	[DataRow("<TargetFrameworks></TargetFrameworks>", "", DisplayName = "Inherited from an SDK")]
	[DataRow("<TargetFramework>net6.0</TargetFramework>", "net8.0", DisplayName = "net6.0 raised to the MSTest 4 floor")]
	[DataRow("<TargetFramework>net7.0</TargetFramework>", "net8.0", DisplayName = "net7.0 raised to the MSTest 4 floor")]
	[DataRow("<TargetFramework>netcoreapp3.1</TargetFramework>", "net8.0", DisplayName = "netcoreapp3.1 raised to the MSTest 4 floor")]
	[DataRow("<TargetFrameworks>net6.0;net8.0</TargetFrameworks>", "net8.0", DisplayName = "Prefers a declared framework MSTest 4 supports")]
	[DataRow("<TargetFrameworks>net6.0;net9.0;net8.0</TargetFrameworks>", "net9.0", DisplayName = "Prefers the first supported declared framework")]
	[DataRow("<TargetFramework>net6.0-windows</TargetFramework>", "net8.0-windows", DisplayName = "Keeps the platform when raising")]
	[DataRow("<TargetFramework>net472</TargetFramework>", "net472", DisplayName = ".NET Framework is left alone")]
	[DataRow("<TargetFrameworks>net48;net8.0</TargetFrameworks>", "net8.0", DisplayName = "Prefers .NET over a .NET Framework listed first")]
	[DataRow("<TargetFrameworks>net472;netstandard2.0;net9.0</TargetFrameworks>", "net9.0", DisplayName = "Prefers .NET past netstandard")]
	[DataRow("<TargetFrameworks>net48;net6.0</TargetFrameworks>", "net8.0", DisplayName = "Raises an old .NET rather than falling back to .NET Framework")]
	[DataRow("<TargetFrameworks>net48;net472</TargetFrameworks>", "net48", DisplayName = "Only .NET Framework keeps the first")]
	[DataRow("<TargetFrameworks>$(LibraryTargetFrameworks)</TargetFrameworks>", "", DisplayName = "An MSBuild property is not copied (#85)")]
	[DataRow("<TargetFramework>$(TargetFrameworkVersion)</TargetFramework>", "", DisplayName = "A single-framework MSBuild property is not copied (#85)")]
	[DataRow("<TargetFrameworks>$(ExtraFrameworks);net9.0</TargetFrameworks>", "net9.0", DisplayName = "A literal framework beside a property is kept (#85)")]
	[DataRow("<!-- <TargetFramework>net10.0</TargetFramework> -->\n<TargetFramework>net9.0</TargetFramework>", "net9.0", DisplayName = "A commented-out framework is ignored (#85)")]
	[DataRow("<!--\n<TargetFramework>net9.0</TargetFramework>\n-->", "", DisplayName = "A framework in a multi-line comment is ignored (#85)")]
	public void TestTargetFrameworkFollowsTheProjectUnderTest(string projectContent, string expected)
	{
		string running = $"net{Environment.Version.Major}.0";

		Assert.AreEqual(string.IsNullOrEmpty(expected) ? running : expected, TestCommand.TestTargetFramework(projectContent));
	}

	/// <summary>
	/// An <c>.slnx</c> solution is XML, so the test project goes in as a <c>Project</c> element rather
	/// than the <c>.sln</c> text block, and running the command again does not add it a second time.
	/// </summary>
	[TestMethod]
	public void ScaffoldTestProjectRegistersTheTestProjectInAnSlnxOnce()
	{
		WriteSolution("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n", "Sample.slnx", "<Solution>\n  <Project Path=\"Sample/Sample.csproj\" />\n</Solution>\n");

		TestCommand.ScaffoldTestProject(solutionDirectory);
		TestCommand.ScaffoldTestProject(solutionDirectory);

		XDocument solution = XDocument.Load(Path.Combine(solutionDirectory, "Sample.slnx"));
		string[] paths = [.. solution.Descendants("Project").Select(project => (string?)project.Attribute("Path") ?? string.Empty)];
		CollectionAssert.AreEqual(SlnxProjectsAfterScaffolding, paths);
	}

	/// <summary>
	/// The new element goes in last, on its own line, indented like its siblings and using the file's
	/// own line endings.
	/// </summary>
	[TestMethod]
	public void AddProjectToSlnxAppendsAnElementInTheFilesOwnStyle()
	{
		const string solution = "<Solution>\r\n  <Project Path=\"Sample/Sample.csproj\" />\r\n</Solution>\r\n";

		string result = TestCommand.AddProjectToSlnx(solution, "Sample.Test/Sample.Test.csproj");

		Assert.AreEqual("<Solution>\r\n  <Project Path=\"Sample/Sample.csproj\" />\r\n  <Project Path=\"Sample.Test/Sample.Test.csproj\" />\r\n</Solution>\r\n", result);
	}

	/// <summary>
	/// A solution with no projects can be written as one self-closing element, which has no closing
	/// tag to insert in front of.
	/// </summary>
	[TestMethod]
	public void AddProjectToSlnxOpensASelfClosingSolution()
	{
		string result = TestCommand.AddProjectToSlnx("<Solution />\n", "Sample.Test/Sample.Test.csproj");

		Assert.AreEqual("<Solution>\n  <Project Path=\"Sample.Test/Sample.Test.csproj\" />\n</Solution>\n", result);
	}

	/// <summary>
	/// A test project already listed, whether inside a solution folder or written with backslashes,
	/// counts as present.
	/// </summary>
	/// <param name="solution">The solution's content.</param>
	[TestMethod]
	[DataRow("<Solution>\n  <Folder Name=\"/tests/\">\n    <Project Path=\"Sample.Test/Sample.Test.csproj\" />\n  </Folder>\n</Solution>\n", DisplayName = "Inside a folder")]
	[DataRow("<Solution>\n  <Project Path=\"Sample.Test\\Sample.Test.csproj\" />\n</Solution>\n", DisplayName = "Backslashes")]
	[DataRow("<Solution>\n  <Project Path=\"sample.test/sample.test.csproj\" />\n</Solution>\n", DisplayName = "Different case")]
	public void AddProjectToSlnxLeavesAListedProjectAlone(string solution) =>
		Assert.AreEqual(solution, TestCommand.AddProjectToSlnx(solution, "Sample.Test/Sample.Test.csproj"));

	/// <summary>
	/// A project whose name is not a C# identifier gets a test class in the namespace the SDK gives its
	/// code, with a class name that compiles, and no hard-coded <c>ktsu.</c> prefix.
	/// </summary>
	[TestMethod]
	public void ScaffoldTestProjectSanitisesANameThatIsNotAnIdentifier()
	{
		WriteSolution(NetEightProject, solutionFileName: "my-app.sln", projectName: "my-app");

		TestCommand.ScaffoldTestProject(solutionDirectory);

		string content = File.ReadAllText(Path.Combine(solutionDirectory, "my-app.Test", "my_appTests.cs"));
		StringAssert.StartsWith(content, "namespace my_app.Test;");
		StringAssert.Contains(content, "public class my_appTests");
	}

	/// <summary>
	/// A <c>RootNamespace</c> the project sets decides the test namespace.
	/// </summary>
	[TestMethod]
	public void ScaffoldTestProjectUsesTheProjectsRootNamespace()
	{
		WriteSolution("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n    <RootNamespace>Foo.Bar</RootNamespace>\n  </PropertyGroup>\n</Project>\n");

		TestCommand.ScaffoldTestProject(solutionDirectory);

		string content = File.ReadAllText(Path.Combine(solutionDirectory, "Sample.Test", "SampleTests.cs"));
		StringAssert.StartsWith(content, "namespace Foo.Bar.Test;");
		StringAssert.Contains(content, "public class SampleTests");
	}

	/// <summary>
	/// Each dot-separated part of a project name becomes an identifier on its own, unless the project
	/// sets a literal <c>RootNamespace</c>.
	/// </summary>
	/// <param name="projectName">The project file's name without its extension.</param>
	/// <param name="projectContent">The project file's content.</param>
	/// <param name="expected">The namespace expected.</param>
	[TestMethod]
	[DataRow("Sample", "", "Sample", DisplayName = "Already an identifier")]
	[DataRow("my-app", "", "my_app", DisplayName = "Dash")]
	[DataRow("2048-game", "", "_2048_game", DisplayName = "Leading digit")]
	[DataRow("Company.3d Tools", "", "Company._3d_Tools", DisplayName = "Per segment")]
	[DataRow("my-app", "<RootNamespace>$(MSBuildProjectName)</RootNamespace>", "my_app", DisplayName = "Property RootNamespace")]
	public void ProjectNamespaceFollowsTheSdk(string projectName, string projectContent, string expected) =>
		Assert.AreEqual(expected, TestCommand.ProjectNamespace(projectName, projectContent));

	/// <summary>
	/// Run from inside the existing test project, the nearest project is the test project. Scaffolding
	/// for it would add <c>Sample.Test.Test</c> to the solution, so the command refuses and writes nothing.
	/// </summary>
	[TestMethod]
	public void ScaffoldRefusesToRunFromInsideTheTestProject()
	{
		const string SolutionContent = "Microsoft Visual Studio Solution File, Format Version 12.00\nProject(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Sample\", \"Sample\\Sample.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\nProject(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"Sample.Test\", \"Sample.Test\\Sample.Test.csproj\", \"{22222222-2222-2222-2222-222222222222}\"\nEndProject\nGlobal\nEndGlobal\n";
		WriteSolution(NetEightProject, solutionContent: SolutionContent);
		string testProjectDirectory = Path.Combine(solutionDirectory, "Sample.Test");
		_ = Directory.CreateDirectory(testProjectDirectory);
		File.WriteAllText(Path.Combine(testProjectDirectory, "Sample.Test.csproj"), "<Project Sdk=\"MSTest.Sdk/4.3.3\">\n</Project>\n");

		InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => TestCommand.ScaffoldTestProject(testProjectDirectory));

		StringAssert.Contains(exception.Message, "Sample.Test is a test project");
		Assert.IsFalse(Directory.Exists(Path.Combine(solutionDirectory, "Sample.Test.Test")), "A Sample.Test.Test project was scaffolded.");
		Assert.AreEqual(SolutionContent, File.ReadAllText(Path.Combine(solutionDirectory, "Sample.sln")));
	}

	/// <summary>
	/// Each of the ways a project marks itself as a test project counts, and a plain project doesn't.
	/// </summary>
	/// <param name="projectName">The project's file name, without the extension.</param>
	/// <param name="content">The project file's content.</param>
	/// <param name="expected">Whether the project is a test project.</param>
	[TestMethod]
	[DataRow("Sample.Test", "<Project Sdk=\"Microsoft.NET.Sdk\" />", true)]
	[DataRow("Sample.Tests", "<Project Sdk=\"Microsoft.NET.Sdk\" />", true)]
	[DataRow("Checks", "<Project>\n  <Sdk Name=\"MSTest.Sdk\" />\n</Project>", true)]
	[DataRow("Checks", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" />\n  </ItemGroup>\n</Project>", true)]
	[DataRow("Checks", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <IsTestProject> True </IsTestProject>\n  </PropertyGroup>\n</Project>", true)]
	[DataRow("Checks", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <IsTestProject>false</IsTestProject>\n  </PropertyGroup>\n</Project>", false)]
	[DataRow("Sample", NetEightProject, false)]
	[DataRow("Sample.Testing", NetEightProject, false)]
	public void IsTestProjectRecognisesTestProjects(string projectName, string content, bool expected)
	{
		string projectFilePath = Path.Combine(solutionDirectory, $"{projectName}.csproj");
		File.WriteAllText(projectFilePath, content);

		Assert.AreEqual(expected, TestCommand.IsTestProject(projectFilePath));
	}

	/// <summary>
	/// Writes a solution and the <c>Sample</c> project it is named after.
	/// </summary>
	/// <param name="projectContent">The project file's content.</param>
	/// <param name="solutionFileName">The solution's file name, <c>Sample.sln</c> unless given.</param>
	/// <param name="solutionContent">The solution's content, unless given a <c>.sln</c> that lists
	/// only the project.</param>
	/// <param name="projectName">The project's name, <c>Sample</c> unless given.</param>
	private void WriteSolution(string projectContent, string solutionFileName = "Sample.sln", string? solutionContent = null, string projectName = "Sample")
	{
		solutionContent ??= $"Microsoft Visual Studio Solution File, Format Version 12.00\nProject(\"{{9A19103F-16F7-4668-BE54-9A1E7A4F7556}}\") = \"{projectName}\", \"{projectName}\\{projectName}.csproj\", \"{{11111111-1111-1111-1111-111111111111}}\"\nEndProject\nGlobal\nEndGlobal\n";
		File.WriteAllText(Path.Combine(solutionDirectory, solutionFileName), solutionContent);
		string projectDirectory = Path.Combine(solutionDirectory, projectName);
		_ = Directory.CreateDirectory(projectDirectory);
		File.WriteAllText(Path.Combine(projectDirectory, $"{projectName}.csproj"), projectContent);
	}

	/// <summary>
	/// Reads back the test project the scaffold wrote.
	/// </summary>
	/// <returns>The test project file's content.</returns>
	private string ReadTestProject() =>
		File.ReadAllText(Path.Combine(solutionDirectory, "Sample.Test", "Sample.Test.csproj"));
}
