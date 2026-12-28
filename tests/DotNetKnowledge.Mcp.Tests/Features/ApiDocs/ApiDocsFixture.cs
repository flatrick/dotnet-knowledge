using System.Diagnostics;
using System.Text.Json;
using DotNetKnowledge.Mcp.Features.ApiDocs;
using DotNetKnowledge.Mcp.Features.ApiDocs.Corpus;
using DotNetKnowledge.Mcp.Sources;

namespace DotNetKnowledge.Mcp.Tests.Features.ApiDocs;

/// <summary>
/// The synced-source fixtures both API-docs suites read from. A query service can only be built
/// over a real git checkout, so every test here pays for one; sharing the construction keeps the
/// two suites reading the same documents.
/// </summary>
internal static class ApiDocsFixture
{
    public static readonly string[] PackageFrameworks = ["net10.0", "net472", "net8.0", "net9.0"];

    private static readonly DateTimeOffset PackageFetchedAt =
        new(2026, 8, 12, 10, 11, 12, TimeSpan.Zero);

    public const string WidgetXml = """
        <Type Name="Widget" FullName="System.Widget">
          <TypeSignature Language="DocId" Value="T:System.Widget" />
          <Members>
            <Member MemberName="Create">
              <MemberSignature Language="C#" Value="public static System.Widget Create(string name);" />
              <MemberSignature Language="DocId" Value="M:System.Widget.Create(System.String)" />
              <Parameters><Parameter Name="name" Type="System.String" /></Parameters>
              <ReturnValue><ReturnType>System.Widget</ReturnType></ReturnValue>
              <Docs>
                <summary>Creates a widget.</summary>
                <param name="name">The widget name.</param>
                <returns>The new widget.</returns>
                <remarks>Names are case-sensitive.</remarks>
              </Docs>
            </Member>
            <Member MemberName="Describe">
              <MemberSignature Language="C#" Value="public string Describe(string name);" />
              <MemberSignature Language="DocId" Value="M:System.Widget.Describe(System.String)" />
              <Parameters><Parameter Name="name" Type="System.String" /></Parameters>
              <Docs>
                <summary>Renders the widget as a <see cref="T:System.String" />.</summary>
                <param name="name">The label applied to <paramref name="name" />.</param>
                <returns>A <see cref="T:System.String" />, or <see langword="null" />.</returns>
                <remarks>See also <see cref="M:System.Widget.Create(System.String)" />.</remarks>
              </Docs>
            </Member>
            <Member MemberName="Convert&lt;TResult&gt;">
              <MemberSignature Language="C#" Value="public TResult Convert&lt;TResult&gt;();" />
              <MemberSignature Language="DocId" Value="M:System.Widget.Convert``1" />
              <Docs><summary>Converts to one type.</summary></Docs>
            </Member>
            <Member MemberName="Convert&lt;TResult,TState&gt;">
              <MemberSignature Language="C#" Value="public TResult Convert&lt;TResult,TState&gt;(TState state);" />
              <MemberSignature Language="DocId" Value="M:System.Widget.Convert``2(``1)" />
              <Docs><summary>Converts with state.</summary></Docs>
            </Member>
          </Members>
        </Type>
        """;

    public const string WidgetKitXml = """
        <Type Name="WidgetKit" FullName="System.WidgetKit">
          <TypeSignature Language="DocId" Value="T:System.WidgetKit" />
          <Base>
            <BaseTypeName>System.WidgetBase</BaseTypeName>
          </Base>
          <Interfaces>
            <Interface>
              <InterfaceName>System.IWidget</InterfaceName>
            </Interface>
          </Interfaces>
          <Members>
            <Member MemberName="Combine">
              <MemberSignature Language="C#" Value="public static string Combine(string[] parts);" />
              <MemberSignature Language="DocId" Value="M:System.WidgetKit.Combine(System.String[])" />
              <Parameters><Parameter Name="parts" Type="System.String[]" /></Parameters>
              <ReturnValue><ReturnType>System.String</ReturnType></ReturnValue>
            </Member>
            <Member MemberName="JoinAll">
              <MemberSignature Language="C#" Value="public static string JoinAll(System.Collections.Generic.IEnumerable&lt;string&gt; parts);" />
              <MemberSignature Language="DocId" Value="M:System.WidgetKit.JoinAll(System.Collections.Generic.IEnumerable{System.String})" />
              <Parameters><Parameter Name="parts" Type="System.Collections.Generic.IEnumerable&lt;System.String&gt;" /></Parameters>
            </Member>
            <Member MemberName="Borrow">
              <MemberSignature Language="C#" Value="public static ref string Borrow();" />
              <MemberSignature Language="DocId" Value="M:System.WidgetKit.Borrow" />
              <ReturnValue><ReturnType>System.String&amp;</ReturnType></ReturnValue>
            </Member>
            <Member MemberName="CompareWith">
              <MemberSignature Language="C#" Value="public static int CompareWith(System.StringComparer comparer);" />
              <MemberSignature Language="DocId" Value="M:System.WidgetKit.CompareWith(System.StringComparer)" />
              <Parameters><Parameter Name="comparer" Type="System.StringComparer" /></Parameters>
            </Member>
          </Members>
        </Type>
        """;

    /// <summary>
    /// A generic type carrying the two structural uses that live outside <c>Base</c>,
    /// <c>Interfaces</c>, <c>Parameters</c> and <c>ReturnValue</c>: generic constraints and
    /// attribute applications, each at both type and member level. The member's attribute names a
    /// type in its arguments rather than as the attribute itself, which is the distinction
    /// <c>isExact</c> reports for an attribute hit.
    /// </summary>
    public const string WidgetPolicyXml = """
        <Type Name="WidgetPolicy&lt;TWidget&gt;" FullName="System.WidgetPolicy&lt;TWidget&gt;">
          <TypeSignature Language="DocId" Value="T:System.WidgetPolicy`1" />
          <TypeParameters>
            <TypeParameter Name="TWidget">
              <Constraints>
                <ParameterAttribute>DefaultConstructorConstraint</ParameterAttribute>
                <BaseTypeName>System.WidgetPolicyBase</BaseTypeName>
                <InterfaceName>System.IWidgetPolicy</InterfaceName>
              </Constraints>
            </TypeParameter>
          </TypeParameters>
          <Attributes>
            <Attribute>
              <AttributeName Language="C#">[System.WidgetMarker]</AttributeName>
              <AttributeName Language="F#">[&lt;System.WidgetMarker&gt;]</AttributeName>
            </Attribute>
          </Attributes>
          <Members>
            <Member MemberName="Adapt&lt;TState&gt;">
              <MemberSignature Language="C#" Value="public static void Adapt&lt;TState&gt;(TState state);" />
              <MemberSignature Language="DocId" Value="M:System.WidgetPolicy`1.Adapt``1(``0)" />
              <TypeParameters>
                <TypeParameter Name="TState">
                  <Constraints>
                    <BaseTypeName>System.WidgetState</BaseTypeName>
                  </Constraints>
                </TypeParameter>
              </TypeParameters>
              <Attributes>
                <Attribute>
                  <AttributeName Language="C#">[System.WidgetMarker(typeof(System.String))]</AttributeName>
                  <AttributeName Language="F#">[&lt;System.WidgetMarker(typeof(System.String))&gt;]</AttributeName>
                </Attribute>
              </Attributes>
              <Parameters><Parameter Name="state" Type="TState" /></Parameters>
            </Member>
          </Members>
        </Type>
        """;

    /// <summary>
    /// The de-suffixed sibling of <see cref="WidgetTraitAttributeXml"/>: a class that shares the
    /// name C# spells the attribute with, which is what makes an application of the attribute
    /// ambiguous to read.
    /// </summary>
    private const string WidgetTraitXml = """
        <Type Name="WidgetTrait" FullName="System.WidgetTrait">
          <TypeSignature Language="DocId" Value="T:System.WidgetTrait" />
        </Type>
        """;

    /// <summary>
    /// The colliding half: applied as <c>[System.WidgetTrait]</c>, while a class of exactly that
    /// name also exists.
    /// </summary>
    private const string WidgetTraitAttributeXml = """
        <Type Name="WidgetTraitAttribute" FullName="System.WidgetTraitAttribute">
          <TypeSignature Language="DocId" Value="T:System.WidgetTraitAttribute" />
          <Base>
            <BaseTypeName>System.Attribute</BaseTypeName>
          </Base>
        </Type>
        """;

    /// <summary>
    /// The non-colliding half: applied as <c>[System.WidgetSeal]</c>, and nothing else is named
    /// <c>System.WidgetSeal</c>, so the short form has one reading.
    /// </summary>
    private const string WidgetSealAttributeXml = """
        <Type Name="WidgetSealAttribute" FullName="System.WidgetSealAttribute">
          <TypeSignature Language="DocId" Value="T:System.WidgetSealAttribute" />
          <Base>
            <BaseTypeName>System.Attribute</BaseTypeName>
          </Base>
        </Type>
        """;

    /// <summary>
    /// A type decorated with both attributes, and taking the colliding class as a parameter, so a
    /// query for that class has structural hits of its own alongside the applications that are not
    /// its.
    /// </summary>
    private const string TraitedWidgetXml = """
        <Type Name="TraitedWidget" FullName="System.TraitedWidget">
          <TypeSignature Language="DocId" Value="T:System.TraitedWidget" />
          <Attributes>
            <Attribute>
              <AttributeName Language="C#">[System.WidgetTrait]</AttributeName>
              <AttributeName Language="F#">[&lt;System.WidgetTrait&gt;]</AttributeName>
            </Attribute>
            <Attribute>
              <AttributeName Language="C#">[System.WidgetSeal]</AttributeName>
              <AttributeName Language="F#">[&lt;System.WidgetSeal&gt;]</AttributeName>
            </Attribute>
          </Attributes>
          <Members>
            <Member MemberName="Apply">
              <MemberSignature Language="C#" Value="public void Apply(System.WidgetTrait trait);" />
              <MemberSignature Language="DocId" Value="M:System.TraitedWidget.Apply(System.WidgetTrait)" />
              <Parameters><Parameter Name="trait" Type="System.WidgetTrait" /></Parameters>
            </Member>
          </Members>
        </Type>
        """;

    /// <summary>
    /// A type that names itself at every place a reference can sit, in its header and in its
    /// members. The package corpus declares the same type, so the two backends can be compared.
    /// </summary>
    public const string NodeXml = """
        <Type Name="Node" FullName="Fixtures.Node">
          <TypeSignature Language="DocId" Value="T:Fixtures.Node" />
          <Base>
            <BaseTypeName>Fixtures.NodeBase&lt;Fixtures.Node&gt;</BaseTypeName>
          </Base>
          <Interfaces>
            <Interface>
              <InterfaceName>System.IEquatable&lt;Fixtures.Node&gt;</InterfaceName>
            </Interface>
          </Interfaces>
          <Attributes>
            <Attribute>
              <AttributeName Language="C#">[Fixtures.Link(typeof(Fixtures.Node))]</AttributeName>
            </Attribute>
          </Attributes>
          <Members>
            <Member MemberName="Attach&lt;TNode&gt;">
              <MemberSignature Language="C#" Value="public static Fixtures.Node Attach&lt;TNode&gt;(Fixtures.Node parent) where TNode : Fixtures.Node;" />
              <MemberSignature Language="DocId" Value="M:Fixtures.Node.Attach``1(Fixtures.Node)" />
              <TypeParameters>
                <TypeParameter Name="TNode">
                  <Constraints>
                    <BaseTypeName>Fixtures.Node</BaseTypeName>
                  </Constraints>
                </TypeParameter>
              </TypeParameters>
              <Attributes>
                <Attribute>
                  <AttributeName Language="C#">[Fixtures.Link(typeof(Fixtures.Node))]</AttributeName>
                </Attribute>
                <Attribute>
                  <AttributeName Language="C#">[Fixtures.Node]</AttributeName>
                </Attribute>
              </Attributes>
              <Parameters><Parameter Name="parent" Type="Fixtures.Node" /></Parameters>
              <ReturnValue><ReturnType>Fixtures.Node</ReturnType></ReturnValue>
            </Member>
          </Members>
        </Type>
        """;

    /// <summary>
    /// Makes <c>[Fixtures.Node]</c> an application of this attribute, not of the class.
    /// </summary>
    public const string NodeAttributeXml = """
        <Type Name="NodeAttribute" FullName="Fixtures.NodeAttribute">
          <TypeSignature Language="DocId" Value="T:Fixtures.NodeAttribute" />
          <Base>
            <BaseTypeName>System.Attribute</BaseTypeName>
          </Base>
        </Type>
        """;

    /// <summary>An enum, whose constants are recorded as returning the enum itself.</summary>
    public const string NodeKindXml = """
        <Type Name="NodeKind" FullName="Fixtures.NodeKind">
          <TypeSignature Language="DocId" Value="T:Fixtures.NodeKind" />
          <Base>
            <BaseTypeName>System.Enum</BaseTypeName>
          </Base>
          <Members>
            <Member MemberName="Leaf">
              <MemberSignature Language="C#" Value="Leaf" />
              <MemberSignature Language="DocId" Value="F:Fixtures.NodeKind.Leaf" />
              <ReturnValue><ReturnType>Fixtures.NodeKind</ReturnType></ReturnValue>
            </Member>
          </Members>
        </Type>
        """;

    /// <summary>The use of <c>Fixtures.NodeKind</c> outside the enum itself.</summary>
    public const string NodeInfoXml = """
        <Type Name="NodeInfo" FullName="Fixtures.NodeInfo">
          <TypeSignature Language="DocId" Value="T:Fixtures.NodeInfo" />
          <Members>
            <Member MemberName="Kind">
              <MemberSignature Language="C#" Value="public Fixtures.NodeKind Kind { get; }" />
              <MemberSignature Language="DocId" Value="P:Fixtures.NodeInfo.Kind" />
              <ReturnValue><ReturnType>Fixtures.NodeKind</ReturnType></ReturnValue>
            </Member>
          </Members>
        </Type>
        """;

    /// <summary>
    /// A type one namespace below <c>System</c>, so a pattern naming <c>System</c> has both a
    /// direct member and a descendant to tell apart. Its name shares no substring with the types
    /// in <c>System</c>, and <c>System.Widgets</c> is a whole segment that <c>Widget</c> must not
    /// match.
    /// </summary>
    public const string GadgetXml = """
        <Type Name="Gadget" FullName="System.Widgets.Gadget">
          <TypeSignature Language="DocId" Value="T:System.Widgets.Gadget" />
        </Type>
        """;

    /// <summary>
    /// A type whose fully-qualified name is <c>System.Widget.Create</c>, so that one symbol string
    /// resolves as a type in the source holding this file and as <c>System.Widget</c>'s member
    /// <c>Create</c> in the source holding <see cref="WidgetXml"/>.
    /// </summary>
    private const string CreateTypeXml = """
        <Type Name="Create" FullName="System.Widget.Create">
          <TypeSignature Language="DocId" Value="T:System.Widget.Create" />
          <Members>
            <Member MemberName="Invoke">
              <MemberSignature Language="C#" Value="public void Invoke();" />
              <MemberSignature Language="DocId" Value="M:System.Widget.Create.Invoke" />
              <Docs><summary>Runs the created widget.</summary></Docs>
            </Member>
          </Members>
        </Type>
        """;

    public static async Task<ApiDocsQueryService> CreateWidgetServiceAsync(string root)
    {
        var repository = Path.Combine(root, "origin");

        // A second type whose name also contains "Widget" so a search for that pattern has more
        // than one match. lookup_api's exact-name resolution never matches this file, so it is
        // invisible to every lookup test that shares this fixture; it exists so
        // search_api("Widget", limit: 1) has a real page boundary to hand a cursor across, and it
        // carries the structural shapes find_api_references reads — a base type, an interface, and
        // parameters whose types are compound rather than bare.
        var pin = await CreateRepositoryAsync(
            repository,
            [
                ("xml/System/Widget.xml", WidgetXml),
                ("xml/System/WidgetKit.xml", WidgetKitXml),
                ("xml/System/WidgetPolicy`1.xml", WidgetPolicyXml),
                ("xml/System.Widgets/Gadget.xml", GadgetXml),
            ]);
        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(catalogPath, repository, pin);
        return await CreateServiceAsync(root, catalogPath, ["dotnet-api-docs"]);
    }

    public static async Task<RepositoryApiDocsBackend> CreateWidgetRepositoryBackendAsync(string root)
        => await CreateRepositoryBackendAsync(
            root,
            [("xml/System/Widget.xml", WidgetXml)]);

    public static async Task<RepositoryApiDocsBackend> CreateRepositoryBackendAsync(
        string root,
        IReadOnlyList<(string RelativePath, string Contents)> files)
    {
        var repository = Path.Combine(root, "origin");
        var pin = await CreateRepositoryAsync(repository, files);
        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(catalogPath, repository, pin);
        var catalog = new SourceCatalog(catalogPath);
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var synchronizer = new SourceSynchronizer(catalog, cache);
        await synchronizer.SyncAsync("dotnet-api-docs", requestedRef: null, CancellationToken.None);
        return await synchronizer.ReadCurrentSourceAsync(
            "dotnet-api-docs",
            snapshot => new RepositoryApiDocsBackend("dotnet-api-docs", snapshot),
            CancellationToken.None);
    }

    public static async Task<PackageApiDocsBackend> CreatePackageBackendAsync(
        string root,
        string framework = "net10.0",
        bool reverseFixtureInsertion = false)
    {
        var supplements = Path.Combine(root, "supplements");
        var corpusDirectory = Path.Combine(supplements, "fixture-package");
        Directory.CreateDirectory(corpusDirectory);
        var definition = PackageDefinition();
        await PackageApiCorpusStore.WriteAsync(
            Path.Combine(corpusDirectory, "net10.0.json"),
            definition,
            "net10.0",
            PackageApiCorpusBuilder.NormalizeForStorage(
                PerturbFixtureCorpus(PackageCorpus(), reverseFixtureInsertion)),
            CancellationToken.None);
        await PackageApiCorpusStore.WriteAsync(
            Path.Combine(corpusDirectory, "net8.0.json"),
            definition,
            "net8.0",
            PackageApiCorpusBuilder.NormalizeForStorage(PerturbFixtureCorpus(new ApiCorpus(3,
            [
                new ApiCorpusType(
                    "T:System.LegacyWidget", "LegacyWidget", "System.LegacyWidget", null,
                    [], [], [], EmptyPackageDocumentation(), []),
                new ApiCorpusType(
                    "T:System.WidgetTrait", "WidgetTrait", "System.WidgetTrait", null,
                    [], [], [], EmptyPackageDocumentation(), []),
                new ApiCorpusType(
                    "T:System.LegacyTraitedWidget", "LegacyTraitedWidget", "System.LegacyTraitedWidget", null,
                    [], [],
                    [new ApiAttributeUse("[System.WidgetTrait]", "System.WidgetTraitAttribute", [])],
                    EmptyPackageDocumentation(), []),
            ], []), reverseFixtureInsertion)),
            CancellationToken.None);

        var packageState = PackageState();
        var snapshot = PackageSnapshot(root, definition, packageState);
        return new PackageApiDocsBackend(snapshot, definition.PackageId, framework);
    }

    public static async Task<ApiDocsQueryService> CreateMergedServiceAsync(
        string root,
        bool reverseFixtureInsertion = false)
    {
        var dotnetRepository = Path.Combine(root, "dotnet-origin");
        var dotnetPin = await CreateRepositoryAsync(
            dotnetRepository,
            [
                ("xml/System/Widget.xml", WidgetXml),
                ("xml/System/WidgetKit.xml", WidgetKitXml),
                ("xml/System/WidgetPolicy`1.xml", WidgetPolicyXml),
                ("xml/System.Widgets/Gadget.xml", GadgetXml),
            ]);
        var roslynRepository = Path.Combine(root, "roslyn-origin");
        var roslynPin = await CreateRepositoryAsync(
            roslynRepository,
            [("dotnet/xml/System/Widget.xml", WidgetXml)]);

        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(
            catalogPath,
            [
                ApiSource("dotnet-api-docs", dotnetRepository, dotnetPin, "xml"),
                ApiSource(
                    "roslyn-api-docs", roslynRepository, roslynPin, "dotnet/xml", PackageDefinition()),
            ]);
        var catalog = new SourceCatalog(catalogPath);
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var synchronizer = new SourceSynchronizer(
            catalog,
            cache,
            [new FixturePackageContributor(reverseFixtureInsertion)]);
        await synchronizer.SyncAsync("dotnet-api-docs", requestedRef: null, CancellationToken.None);
        await synchronizer.SyncAsync("roslyn-api-docs", requestedRef: null, CancellationToken.None);
        return new ApiDocsQueryService(catalog, cache, synchronizer);
    }

    public static async Task<ApiDocsQueryService> CreateMultiPackageServiceAsync(
        string root,
        bool reverseDefinitions = false,
        bool reverseStates = false,
        bool disagreeOnFrameworks = false)
    {
        var dotnetRepository = Path.Combine(root, "dotnet-origin");
        var dotnetPin = await CreateRepositoryAsync(
            dotnetRepository,
            [
                ("xml/System/Widget.xml", WidgetXml),
                ("xml/System/WidgetKit.xml", WidgetKitXml),
                ("xml/System/WidgetPolicy`1.xml", WidgetPolicyXml),
            ]);
        var roslynRepository = Path.Combine(root, "roslyn-origin");
        var roslynPin = await CreateRepositoryAsync(
            roslynRepository,
            [("dotnet/xml/System/Widget.xml", WidgetXml)]);
        var definitions = MultiPackageDefinitions(disagreeOnFrameworks);
        if (reverseDefinitions)
            definitions = definitions.Reverse().ToArray();

        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(
            catalogPath,
            [
                ApiSource("dotnet-api-docs", dotnetRepository, dotnetPin, "xml"),
                ApiSource("roslyn-api-docs", roslynRepository, roslynPin, "dotnet/xml", definitions),
            ]);
        var catalog = new SourceCatalog(catalogPath);
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var synchronizer = new SourceSynchronizer(
            catalog,
            cache,
            [new FixturePackageContributor(reverseFixtureInsertion: false, reverseStates)]);
        await synchronizer.SyncAsync("dotnet-api-docs", requestedRef: null, CancellationToken.None);
        await synchronizer.SyncAsync("roslyn-api-docs", requestedRef: null, CancellationToken.None);
        return new ApiDocsQueryService(catalog, cache, synchronizer);
    }

    public static async Task<ApiDocsQueryService> ReopenMultiPackageServiceAsync(
        string root,
        bool reverseDefinitions,
        bool reverseStates)
    {
        var dotnetRepository = Path.Combine(root, "dotnet-origin");
        var roslynRepository = Path.Combine(root, "roslyn-origin");
        var dotnetPin = (await RunGitAsync(dotnetRepository, "rev-parse", "HEAD")).Trim();
        var roslynPin = (await RunGitAsync(roslynRepository, "rev-parse", "HEAD")).Trim();
        var definitions = MultiPackageDefinitions(disagreeOnFrameworks: false);
        if (reverseDefinitions)
            definitions = definitions.Reverse().ToArray();
        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(
            catalogPath,
            [
                ApiSource("dotnet-api-docs", dotnetRepository, dotnetPin, "xml"),
                ApiSource("roslyn-api-docs", roslynRepository, roslynPin, "dotnet/xml", definitions),
            ]);

        var cache = new SourceCache(Path.Combine(root, "cache"));
        var state = cache.TryReadState("roslyn-api-docs")
            ?? throw new InvalidOperationException("The multi-package fixture state is missing.");
        var packages = reverseStates
            ? state.ApiPackages.Reverse().ToArray()
            : state.ApiPackages.OrderBy(item => item.PackageId, StringComparer.Ordinal).ToArray();
        cache.WriteState("roslyn-api-docs", state with { ApiPackages = packages });
        var catalog = new SourceCatalog(catalogPath);
        return new ApiDocsQueryService(catalog, cache, new SourceSynchronizer(catalog, cache));
    }

    public static (string[] Definitions, string[] States) ReadMultiPackageOrders(string root)
    {
        var catalog = new SourceCatalog(Path.Combine(root, "sources.json"));
        var definitions = catalog.Sources["roslyn-api-docs"].ApiPackages!
            .Select(package => package.PackageId)
            .ToArray();
        var state = new SourceCache(Path.Combine(root, "cache")).TryReadState("roslyn-api-docs")
            ?? throw new InvalidOperationException("The multi-package fixture state is missing.");
        return (
            definitions,
            state.ApiPackages.Select(package => package.PackageId).ToArray());
    }

    public static async Task UpdateMergedPackageRevisionAsync(
        string root,
        string version,
        string sha512)
    {
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var state = cache.TryReadState("roslyn-api-docs")
            ?? throw new InvalidOperationException("The merged fixture package state is missing.");
        var package = state.ApiPackages.Single() with { Version = version, Sha512 = sha512 };
        var supplements = cache.SupplementsDirectoryFor("roslyn-api-docs", state.Generation);
        await WriteFixtureCorpusAsync(
            supplements,
            PackageDefinition(),
            package,
            "net10.0",
            MergedPackageCorpus(),
            reverseFixtureInsertion: false);
        cache.WriteState(
            "roslyn-api-docs",
            state with { Ref = "head:main", ApiPackages = [package] });
    }

    public static async Task UpdateMergedGitRevisionAsync(string root)
    {
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var state = cache.TryReadState("roslyn-api-docs")
            ?? throw new InvalidOperationException("The merged fixture source state is missing.");
        var repository = cache.RepositoryDirectoryFor("roslyn-api-docs", state.Generation);
        await File.WriteAllTextAsync(
            Path.Combine(repository, "dotnet", "xml", "System", "CursorOnly.xml"),
            "<Type Name=\"CursorOnly\" FullName=\"System.CursorOnly\"><TypeSignature Language=\"DocId\" Value=\"T:System.CursorOnly\" /></Type>");
        await RunGitAsync(repository, "config", "user.email", "tests@example.invalid");
        await RunGitAsync(repository, "config", "user.name", "Tests");
        await RunGitAsync(repository, "add", ".");
        await RunGitAsync(repository, "commit", "-m", "cursor revision");
        var commit = (await RunGitAsync(repository, "rev-parse", "HEAD")).Trim();
        cache.WriteState(
            "roslyn-api-docs",
            state with { Ref = "head:main", Commit = commit });
    }

    public static SourceSnapshot PackageSnapshot(
        string root,
        ApiPackageDefinition? definition = null,
        ApiPackageSyncState? packageState = null,
        string sourceRef = "pinned",
        IReadOnlyList<ApiPackageDefinition>? configuredPackages = null,
        IReadOnlyList<ApiPackageSyncState>? synchronizedPackages = null)
    {
        definition ??= PackageDefinition();
        packageState ??= PackageState();
        const string sourceCommit = "0123456789abcdef0123456789abcdef01234567";
        var sourceDefinition = new SourceDefinition(
            "test/roslyn-api-docs", "https://example.invalid/roslyn", sourceCommit,
            "main", ["dotnet/xml"], "Test API docs.", configuredPackages ?? [definition]);
        var sourceState = new SourceSyncState(
            SourceSyncState.CurrentSchemaVersion,
            "roslyn-api-docs", sourceDefinition.Repository, sourceDefinition.Url, sourceRef,
            sourceCommit, PackageFetchedAt, sourceDefinition.Sparse, "generation-1",
            synchronizedPackages ?? [packageState]);
        var cache = new SourceCache(Path.Combine(root, ".fixture-source-cache"));
        cache.WriteState(sourceState.Name, sourceState);
        sourceState = cache.TryReadState(sourceState.Name)
            ?? throw new InvalidOperationException("The package fixture source state is not production-valid.");
        return new SourceSnapshot(
            sourceDefinition,
            sourceState,
            root,
            Path.Combine(root, "repository"),
            Path.Combine(root, "supplements"));
    }

    public static ApiPackageDefinition PackageDefinition() => new(
        "Fixture.Package",
        "Fixture.Package",
        "https://feed.test/v3/index.json",
        "1.2.3",
        Convert.ToBase64String(Enumerable.Repeat((byte)0x5a, 64).ToArray()),
        "net10.0");

    private static ApiPackageDefinition[] MultiPackageDefinitions(bool disagreeOnFrameworks) =>
    [
        new ApiPackageDefinition(
            "Fixture.Alpha", "Fixture.Alpha", "https://feed.test/v3/index.json", "1.0.0",
            Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 64).ToArray()), "net10.0"),
        new ApiPackageDefinition(
            "Fixture.Zeta", "Fixture.Zeta", "https://feed.test/v3/index.json", "2.0.0",
            Convert.ToBase64String(Enumerable.Repeat((byte)0x5a, 64).ToArray()),
            disagreeOnFrameworks ? "net9.0" : "net10.0"),
    ];

    public static ApiPackageSyncState PackageState(
        string corpusDirectory = "fixture-package",
        IReadOnlyList<string>? availableFrameworks = null,
        int corpusSchemaVersion = PackageApiCorpusStore.SchemaVersion) => new(
        "Fixture.Package",
        "Fixture.Package",
        "1.2.3",
        Convert.ToBase64String(Enumerable.Repeat((byte)0x5a, 64).ToArray()),
        "https://feed.test/v3/index.json",
        PackageFetchedAt,
        "net10.0",
        availableFrameworks ?? ["net10.0", "net8.0"],
        corpusDirectory,
        corpusSchemaVersion);

    public static async Task WritePackageCorpusAsync(
        string root,
        ApiPackageSyncState state,
        string framework)
    {
        var directory = Path.Combine(root, "supplements", state.CorpusDirectory);
        Directory.CreateDirectory(directory);
        await PackageApiCorpusStore.WriteAsync(
            Path.Combine(directory, framework + ".json"),
            PackageDefinition().WithSynchronizedContent(state.Version, state.Sha512),
            framework,
            PackageApiCorpusBuilder.NormalizeForStorage(PackageCorpus()),
            CancellationToken.None);
    }

    private static ApiCorpus PackageCorpus()
    {
        var longSummary = "Needle " + new string('x', 340);
        return new ApiCorpus(3,
        [
            new ApiCorpusType(
                "T:System.StringDerived", "StringDerived", "System.StringDerived",
                new ApiTypeUse(null, "string", ["System.String"]),
                [new ApiTypeUse(
                    null,
                    "System.Collections.Generic.IEnumerable<string>",
                    ["System.Collections.Generic.IEnumerable", "System.String"])],
                [new ApiTypeUse("T", "string", ["System.String"])],
                [new ApiAttributeUse(
                    "[System.WidgetMarker(typeof(string))]",
                    "System.WidgetMarkerAttribute",
                    ["System.String"]),
                 new ApiAttributeUse(
                     "[System.WidgetMarker(typeof(string))]",
                     "System.WidgetMarkerAttribute",
                     ["System.String"])],
                new ApiDocumentation(
                    longSummary,
                    [],
                    [new ApiNamedDocumentation("T", "Needle type parameter.")],
                    null,
                    "Needle value.",
                    "Needle remarks.",
                    [new ApiNamedDocumentation("T:System.Exception", "Needle exception.")]),
                [
                    new ApiCorpusMember(
                        "M:System.StringDerived.Transform(System.String[])",
                        "Transform",
                        "Method",
                        "public ref string Transform(string[] values);",
                        [new ApiTypeUse("values", "string[]", ["System.String"])],
                        new ApiTypeUse(null, "ref string", ["System.String"]),
                        [],
                        [],
                        new ApiDocumentation(
                            "Transforms a Needle value.",
                            [new ApiNamedDocumentation("values", "Needle values.")],
                            [],
                            "Returns the Needle result.",
                            null,
                            null,
                            [])),
                ]),
            new ApiCorpusType(
                "T:System.Box`1", "Box<T>", "System.Box<T>", null,
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:Fixtures.Outer`1", "Outer<T>", "Fixtures.Outer<T>", null,
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:Fixtures.Outer`1.Inner`1", "Inner<U>", "Fixtures.Outer<T>.Inner<U>", null,
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:Fixtures.HierarchyConsumer", "HierarchyConsumer", "Fixtures.HierarchyConsumer",
                new ApiTypeUse(
                    null,
                    "Fixtures.NullableBase<(string, System.Uri?)>",
                    ["Fixtures.NullableBase", "System.String", "System.Uri", "System.ValueTuple"]),
                [new ApiTypeUse(
                    null,
                    "Fixtures.IHierarchy<Fixtures.Outer<string>.Inner<System.Uri?>>",
                    ["Fixtures.IHierarchy", "Fixtures.Outer.Inner", "System.String", "System.Uri"])],
                [], [], EmptyPackageDocumentation(),
                [
                    new ApiCorpusMember(
                        "M:Fixtures.HierarchyConsumer.Use(System.Int32*,Fixtures.Outer{System.String}.Inner{System.Uri})",
                        "Use",
                        "Method",
                        "public void Use(int* pointer, Fixtures.Outer<string>.Inner<System.Uri?> nested);",
                        [
                            new ApiTypeUse("pointer", "int*", ["System.Int32"]),
                            new ApiTypeUse(
                                "nested",
                                "Fixtures.Outer<string>.Inner<System.Uri?>",
                                ["Fixtures.Outer.Inner", "System.String", "System.Uri"]),
                        ],
                        null, [], [], EmptyPackageDocumentation()),
                ]),
            new ApiCorpusType(
                "T:System.Widget", "Widget", "System.Widget", null, [], [], [],
                EmptyPackageDocumentation(),
                [
                    new ApiCorpusMember(
                        "M:System.Widget.Create(System.String)",
                        "Create",
                        "Method",
                        "public static System.Widget Create(string name);",
                        [new ApiTypeUse("name", "System.String", ["System.String"])],
                        new ApiTypeUse(null, "System.Widget", ["System.Widget"]),
                        [],
                        [],
                        new ApiDocumentation(
                            "Creates a widget.",
                            [new ApiNamedDocumentation("name", "The widget name.")],
                            [],
                            "The new widget.",
                            null,
                            "Names are case-sensitive.",
                            [])),
                    new ApiCorpusMember(
                        "M:System.Widget.Convert``1",
                        "Convert<TResult>",
                        "Method",
                        "public TResult Convert<TResult>();",
                        [], null, [], [], EmptyPackageDocumentation()),
                ]),
            new ApiCorpusType(
                "T:System.Widgets.Gadget", "Gadget", "System.Widgets.Gadget", null,
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:System.WidgetTrait", "WidgetTrait", "System.WidgetTrait", null,
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:System.WidgetTraitAttribute", "WidgetTraitAttribute", "System.WidgetTraitAttribute",
                new ApiTypeUse(null, "System.Attribute", ["System.Attribute"]),
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:System.WidgetSealAttribute", "WidgetSealAttribute", "System.WidgetSealAttribute",
                new ApiTypeUse(null, "System.Attribute", ["System.Attribute"]),
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:System.TraitedWidget", "TraitedWidget", "System.TraitedWidget", null,
                [], [],
                [
                    new ApiAttributeUse("[System.WidgetTrait]", "System.WidgetTraitAttribute", []),
                    new ApiAttributeUse("[System.WidgetSeal]", "System.WidgetSealAttribute", []),
                ],
                EmptyPackageDocumentation(),
                [
                    new ApiCorpusMember(
                        "M:System.TraitedWidget.Apply(System.WidgetTrait)",
                        "Apply",
                        "Method",
                        "public void Apply(System.WidgetTrait trait);",
                        [new ApiTypeUse("trait", "System.WidgetTrait", ["System.WidgetTrait"])],
                        null, [], [], EmptyPackageDocumentation()),
                ]),
            new ApiCorpusType(
                "T:Fixtures.Node", "Node", "Fixtures.Node",
                new ApiTypeUse(
                    null, "Fixtures.NodeBase<Fixtures.Node>", ["Fixtures.Node", "Fixtures.NodeBase"]),
                [new ApiTypeUse(
                    null, "System.IEquatable<Fixtures.Node>", ["Fixtures.Node", "System.IEquatable"])],
                [],
                [new ApiAttributeUse(
                    "[Fixtures.Link(typeof(Fixtures.Node))]", "Fixtures.LinkAttribute", ["Fixtures.Node"])],
                EmptyPackageDocumentation(),
                [
                    new ApiCorpusMember(
                        "M:Fixtures.Node.Attach``1(Fixtures.Node)",
                        "Attach<TNode>",
                        "method",
                        "public static Fixtures.Node Attach<TNode>(Fixtures.Node parent) where TNode : Fixtures.Node;",
                        [new ApiTypeUse("parent", "Fixtures.Node", ["Fixtures.Node"])],
                        new ApiTypeUse(null, "Fixtures.Node", ["Fixtures.Node"]),
                        [new ApiTypeUse("TNode", "Fixtures.Node", ["Fixtures.Node"])],
                        [
                            new ApiAttributeUse(
                                "[Fixtures.Link(typeof(Fixtures.Node))]", "Fixtures.LinkAttribute", ["Fixtures.Node"]),
                            new ApiAttributeUse("[Fixtures.Node]", "Fixtures.NodeAttribute", []),
                        ],
                        EmptyPackageDocumentation()),
                ]),
            new ApiCorpusType(
                "T:Fixtures.NodeAttribute", "NodeAttribute", "Fixtures.NodeAttribute",
                new ApiTypeUse(null, "System.Attribute", ["System.Attribute"]),
                [], [], [], EmptyPackageDocumentation(), []),
            new ApiCorpusType(
                "T:Fixtures.NodeKind", "NodeKind", "Fixtures.NodeKind",
                new ApiTypeUse(null, "System.Enum", ["System.Enum"]),
                [], [], [], EmptyPackageDocumentation(),
                [
                    new ApiCorpusMember(
                        "F:Fixtures.NodeKind.Leaf", "Leaf", "field",
                        "public const Fixtures.NodeKind Leaf;", [],
                        new ApiTypeUse(null, "Fixtures.NodeKind", ["Fixtures.NodeKind"]),
                        [], [], EmptyPackageDocumentation()),
                ]),
            new ApiCorpusType(
                "T:Fixtures.NodeInfo", "NodeInfo", "Fixtures.NodeInfo", null,
                [], [], [], EmptyPackageDocumentation(),
                [
                    new ApiCorpusMember(
                        "P:Fixtures.NodeInfo.Kind", "Kind", "property",
                        "public Fixtures.NodeKind Kind { get; }", [],
                        new ApiTypeUse(null, "Fixtures.NodeKind", ["Fixtures.NodeKind"]),
                        [], [], EmptyPackageDocumentation()),
                ]),
        ], []);
    }

    private static ApiCorpus MergedPackageCorpus()
    {
        var corpus = PackageCorpus();
        return corpus with
        {
            Types = corpus.Types.Select(type => type.EcmaId == "T:System.Widget"
                ? type with
                {
                    Members =
                    [
                        .. type.Members,
                        new ApiCorpusMember(
                            "M:System.Widget.PackageOnly(System.Int32)",
                            "PackageOnly",
                            "Method",
                            "public void PackageOnly(int value);",
                            [new ApiTypeUse("value", "int", ["System.Int32"])],
                            null, [], [],
                            new ApiDocumentation(
                                "Exists only in the package supplement.",
                                [new ApiNamedDocumentation("value", "The package-only value.")],
                                [], null, null, null, [])),
                    ],
                }
                : type).ToArray(),
        };
    }

    private static ApiCorpus PerturbFixtureCorpus(ApiCorpus corpus, bool reverse)
    {
        if (!reverse)
            return corpus;
        return corpus with
        {
            Types = corpus.Types.Reverse().Select(type => type with
            {
                Interfaces = type.Interfaces.Reverse().Select(ReverseTypeNames).ToArray(),
                Constraints = type.Constraints.Reverse().Select(ReverseTypeNames).ToArray(),
                Attributes = type.Attributes.Reverse().Select(attribute => attribute with
                {
                    ArgumentTypeNames = attribute.ArgumentTypeNames.Reverse().ToArray(),
                }).ToArray(),
                Members = type.Members.Reverse().Select(member => member with
                {
                    Constraints = member.Constraints.Reverse().Select(ReverseTypeNames).ToArray(),
                    Attributes = member.Attributes.Reverse().Select(attribute => attribute with
                    {
                        ArgumentTypeNames = attribute.ArgumentTypeNames.Reverse().ToArray(),
                    }).ToArray(),
                }).ToArray(),
            }).ToArray(),
        };
    }

    private static ApiTypeUse ReverseTypeNames(ApiTypeUse use) => use with
    {
        TypeNames = use.TypeNames.Reverse().ToArray(),
    };

    private static ApiDocumentation EmptyPackageDocumentation() =>
        new(null, [], [], null, null, null, []);

    private sealed class FixturePackageContributor(
        bool reverseFixtureInsertion,
        bool reverseStates = false,
        IReadOnlyDictionary<string, string[]>? frameworksByPackage = null)
        : ISourceGenerationContributor
    {
        public bool AppliesTo(SourceDefinition definition) =>
            definition.ApiPackages is { Count: > 0 };

        public async Task<IReadOnlyList<ApiPackageSyncState>> BuildAsync(
            SourceDefinition definition,
            string refLabel,
            string repositoryDirectory,
            string supplementsDirectory,
            IProgress<string>? progress,
            CancellationToken cancellationToken)
        {
            var states = new List<ApiPackageSyncState>();
            foreach (var packageDefinition in definition.ApiPackages!)
            {
                var state = PackageStateFor(packageDefinition);
                if (frameworksByPackage is not null)
                {
                    state = state with { AvailableFrameworks = frameworksByPackage[packageDefinition.PackageId] };
                    foreach (var framework in state.AvailableFrameworks)
                    {
                        await WriteFixtureCorpusAsync(
                            supplementsDirectory,
                            packageDefinition,
                            state,
                            framework,
                            framework == "net10.0" ? MergedPackageCorpus() : LegacyPackageCorpus(),
                            reverseFixtureInsertion,
                            cancellationToken);
                    }
                    states.Add(state);
                    continue;
                }

                await WriteFixtureCorpusAsync(
                    supplementsDirectory,
                    packageDefinition,
                    state,
                    "net10.0",
                    MergedPackageCorpus(),
                    reverseFixtureInsertion,
                    cancellationToken);
                await WriteFixtureCorpusAsync(
                    supplementsDirectory,
                    packageDefinition,
                    state,
                    "net8.0",
                    LegacyPackageCorpus(),
                    reverseFixtureInsertion,
                    cancellationToken);
                foreach (var framework in new[] { "net472", "net9.0" })
                {
                    await WriteFixtureCorpusAsync(
                        supplementsDirectory,
                        packageDefinition,
                        state,
                        framework,
                        new ApiCorpus(3, [], []),
                        reverseFixtureInsertion,
                        cancellationToken);
                }
                states.Add(state);
            }

            var canonicalStates = states
                .OrderBy(state => state.PackageId, StringComparer.Ordinal)
                .ToArray();
            return reverseStates ? canonicalStates.Reverse().ToArray() : canonicalStates;
        }
    }

    private static ApiPackageSyncState PackageStateFor(ApiPackageDefinition definition) => new(
        definition.PackageId,
        definition.AssemblyName,
        definition.Version,
        definition.Sha512,
        definition.Feed,
        PackageFetchedAt,
        definition.DefaultFramework,
        PackageFrameworks,
        "fixture-" + definition.PackageId.ToLowerInvariant().Replace('.', '-'),
        PackageApiCorpusStore.SchemaVersion);

    private static async Task WriteFixtureCorpusAsync(
        string supplementsDirectory,
        ApiPackageDefinition definition,
        ApiPackageSyncState state,
        string framework,
        ApiCorpus corpus,
        bool reverseFixtureInsertion,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(supplementsDirectory, state.CorpusDirectory);
        Directory.CreateDirectory(directory);
        await PackageApiCorpusStore.WriteAsync(
            Path.Combine(directory, framework + ".json"),
            definition.WithSynchronizedContent(state.Version, state.Sha512),
            framework,
            PackageApiCorpusBuilder.NormalizeForStorage(
                PerturbFixtureCorpus(corpus, reverseFixtureInsertion)),
            cancellationToken);
    }

    private static ApiCorpus LegacyPackageCorpus() => new(3,
    [
        new ApiCorpusType(
            "T:System.LegacyWidget", "LegacyWidget", "System.LegacyWidget", null,
            [], [], [], EmptyPackageDocumentation(), []),
        new ApiCorpusType(
            "T:System.WidgetTrait", "WidgetTrait", "System.WidgetTrait", null,
            [], [], [], EmptyPackageDocumentation(), []),
        new ApiCorpusType(
            "T:System.LegacyTraitedWidget", "LegacyTraitedWidget", "System.LegacyTraitedWidget", null,
            [], [],
            [new ApiAttributeUse("[System.WidgetTrait]", "System.WidgetTraitAttribute", [])],
            EmptyPackageDocumentation(), []),
    ], []);

    /// <summary>
    /// A source holding both an attribute type whose C# short form names nothing else and one whose
    /// short form is also a class, which are the two readings an application has to be resolved
    /// against. Kept apart from <see cref="CreateWidgetServiceAsync"/> so the name-search fixtures
    /// stay what they are.
    /// </summary>
    public static async Task<ApiDocsQueryService> CreateAttributeSiblingServiceAsync(string root)
    {
        var repository = Path.Combine(root, "origin");
        var pin = await CreateRepositoryAsync(
            repository,
            [
                ("xml/System/WidgetTrait.xml", WidgetTraitXml),
                ("xml/System/WidgetTraitAttribute.xml", WidgetTraitAttributeXml),
                ("xml/System/WidgetSealAttribute.xml", WidgetSealAttributeXml),
                ("xml/System/TraitedWidget.xml", TraitedWidgetXml),
            ]);
        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(catalogPath, repository, pin);
        return await CreateServiceAsync(root, catalogPath, ["dotnet-api-docs"]);
    }

    /// <summary>
    /// Both API sources synced, holding documents that overlap: <c>System.Widget.Create</c> is a
    /// member in <c>dotnet-api-docs</c> and a type in <c>roslyn-api-docs</c>. The configured pair
    /// has disjoint namespace trees, so nothing but a fixture reaches the disagreement.
    /// </summary>
    /// <remarks>
    /// <c>roslyn-api-docs</c> roots its documents at <c>dotnet/xml</c> rather than <c>xml</c>,
    /// which is what <c>ApiDocsQueryService.ApiRootSegments</c> declares.
    /// </remarks>
    public static async Task<ApiDocsQueryService> CreateOverlappingSourcesServiceAsync(string root)
    {
        var dotnetRepository = Path.Combine(root, "origin");
        var dotnetPin = await CreateRepositoryAsync(
            dotnetRepository,
            [
                ("xml/System/Widget.xml", WidgetXml),
                ("xml/System/WidgetKit.xml", WidgetKitXml),
                ("xml/System/WidgetPolicy`1.xml", WidgetPolicyXml),
            ]);
        var roslynRepository = Path.Combine(root, "roslyn-origin");
        var roslynPin = await CreateRepositoryAsync(
            roslynRepository,
            [("dotnet/xml/System.Widget/Create.xml", CreateTypeXml)]);

        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(
            catalogPath,
            [
                ApiSource("dotnet-api-docs", dotnetRepository, dotnetPin, "xml"),
                ApiSource("roslyn-api-docs", roslynRepository, roslynPin, "dotnet/xml"),
            ]);
        return await CreateServiceAsync(root, catalogPath, ["dotnet-api-docs", "roslyn-api-docs"]);
    }

    public static Task WriteCatalogAsync(string path, string repository, string pin) =>
        WriteCatalogAsync(path, [ApiSource("dotnet-api-docs", repository, pin, "xml")]);

    public static async Task<string> RunGitAsync(string? workingDirectory, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            },
        };

        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        process.Start();
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.AreEqual(0, process.ExitCode, $"git {string.Join(' ', arguments)} failed: {stderr}");
        return stdout;
    }

    public static void DeleteDirectory(string path)
    {
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);

        Directory.Delete(path, recursive: true);
    }

    private static async Task<ApiDocsQueryService> CreateServiceAsync(
        string root,
        string catalogPath,
        IReadOnlyList<string> sourceNames)
    {
        var catalog = new SourceCatalog(catalogPath);
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var synchronizer = new SourceSynchronizer(catalog, cache);
        foreach (var sourceName in sourceNames)
            await synchronizer.SyncAsync(sourceName, requestedRef: null, CancellationToken.None);

        return new ApiDocsQueryService(catalog, cache, synchronizer);
    }

    private static async Task<string> CreateRepositoryAsync(
        string repository,
        IReadOnlyList<(string RelativePath, string Content)> files)
    {
        Directory.CreateDirectory(repository);
        await RunGitAsync(null, "init", "--initial-branch=main", repository);
        await RunGitAsync(repository, "config", "user.email", "tests@example.invalid");
        await RunGitAsync(repository, "config", "user.name", "Tests");
        foreach (var (relativePath, content) in files)
        {
            var target = Path.Combine(repository, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, content);
        }

        await RunGitAsync(repository, "add", ".");
        await RunGitAsync(repository, "commit", "-m", "docs");
        return (await RunGitAsync(repository, "rev-parse", "HEAD")).Trim();
    }

    private static async Task WriteCatalogAsync(
        string path,
        IReadOnlyList<KeyValuePair<string, object>> sources)
    {
        var document = new
        {
            schemaVersion = 1,
            sources = sources.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal),
        };

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(document));
    }

    private static KeyValuePair<string, object> ApiSource(
        string name,
        string repository,
        string pin,
        string sparse,
        ApiPackageDefinition? package = null) =>
        ApiSource(name, repository, pin, sparse, package is null ? [] : [package]);

    private static KeyValuePair<string, object> ApiSource(
        string name,
        string repository,
        string pin,
        string sparse,
        IReadOnlyList<ApiPackageDefinition> packages) =>
        new(name, new
        {
            repository = "test/" + name,
            url = repository,
            pin,
            head = "main",
            sparse = new[] { sparse },
            purpose = "Test API docs.",
            apiPackages = packages,
        });

    private static KeyValuePair<string, object> PackageOnlySource(
        string name,
        ApiPackageDefinition package) =>
        new(name, new
        {
            repository = "nuget/" + package.PackageId,
            purpose = "Test checkout-less API source.",
            checkout = false,
            apiPackages = new[] { package },
        });

    public static ApiPackageDefinition IndependentPackageDefinition() => new(
        "Fixture.Independent",
        "Fixture.Independent",
        "https://feed.test/v3/index.json",
        "9.0.0",
        Convert.ToBase64String(Enumerable.Repeat((byte)0x63, 64).ToArray()),
        "net10.0",
        Cohort: false);

    /// <summary>
    /// <c>dotnet-api-docs</c> and <c>roslyn-api-docs</c> synced exactly as in
    /// <see cref="CreateMergedServiceAsync"/>, plus a checkout-less <c>msbuild-framework</c> source
    /// carrying its own independently-versioned package -- the shape a cross-source unfiltered
    /// query has to compose.
    /// </summary>
    public static Task<ApiDocsQueryService> CreateCrossSourcePackageServiceAsync(string root) =>
        CreateCrossSourcePackageServiceAsync(root, [PackageDefinition()], frameworksByPackage: null);

    /// <summary>
    /// The same sources with the framework sets the real catalog has: <c>net10.0</c> everywhere,
    /// <c>net8.0</c> in one Roslyn package only, and <c>net472</c> in the other one and in the
    /// independent package. No package has <c>net9.0</c>.
    /// </summary>
    public static Task<ApiDocsQueryService> CreateUnevenFrameworkServiceAsync(string root) =>
        CreateCrossSourcePackageServiceAsync(
            root,
            MultiPackageDefinitions(disagreeOnFrameworks: false),
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["Fixture.Alpha"] = ["net10.0", "net8.0"],
                ["Fixture.Zeta"] = ["net10.0", "net472"],
                ["Fixture.Independent"] = ["net10.0", "net472"],
            });

    private static async Task<ApiDocsQueryService> CreateCrossSourcePackageServiceAsync(
        string root,
        ApiPackageDefinition[] roslynPackages,
        IReadOnlyDictionary<string, string[]>? frameworksByPackage)
    {
        var dotnetRepository = Path.Combine(root, "dotnet-origin");
        var dotnetPin = await CreateRepositoryAsync(
            dotnetRepository,
            [
                ("xml/System/Widget.xml", WidgetXml),
                ("xml/System/WidgetKit.xml", WidgetKitXml),
                ("xml/System/WidgetPolicy`1.xml", WidgetPolicyXml),
                ("xml/System.Widgets/Gadget.xml", GadgetXml),
            ]);
        var roslynRepository = Path.Combine(root, "roslyn-origin");
        var roslynPin = await CreateRepositoryAsync(
            roslynRepository,
            [("dotnet/xml/System/Widget.xml", WidgetXml)]);

        var catalogPath = Path.Combine(root, "sources.json");
        await WriteCatalogAsync(
            catalogPath,
            [
                ApiSource("dotnet-api-docs", dotnetRepository, dotnetPin, "xml"),
                ApiSource(
                    "roslyn-api-docs", roslynRepository, roslynPin, "dotnet/xml", roslynPackages),
                PackageOnlySource("msbuild-framework", IndependentPackageDefinition()),
            ]);
        var catalog = new SourceCatalog(catalogPath);
        var cache = new SourceCache(Path.Combine(root, "cache"));
        var synchronizer = new SourceSynchronizer(
            catalog,
            cache,
            [new FixturePackageContributor(
                reverseFixtureInsertion: false, frameworksByPackage: frameworksByPackage)]);
        await synchronizer.SyncAsync("dotnet-api-docs", requestedRef: null, CancellationToken.None);
        await synchronizer.SyncAsync("roslyn-api-docs", requestedRef: null, CancellationToken.None);
        await synchronizer.SyncAsync("msbuild-framework", requestedRef: null, CancellationToken.None);
        return new ApiDocsQueryService(catalog, cache, synchronizer);
    }
}
