# Design — the dotnet-knowledge MCP server

## What it is for

An agent working on .NET code needs three kinds of reference material, and getting any of them from
a web search risks an answer describing a different version than the one in the project:

- **API shape** — signatures, overloads, parameter names, doc summaries for Roslyn and the BCL.
- **Language design** — proposals, specification text, and LDM notes for C# and VB.NET.
- **Worked examples** — what a given feature actually looks like at a given language version and TFM.

This server provides all three locally and states which revision each answer came from.

The source and API-doc tools are implemented; language-design and example tools below are the
remaining surface. This document describes the intended surface throughout;
[`docs/backlog/`](../backlog/README.md) records deferred work against it.

## One class of source

Every source this server can query is fetched on demand into a per-user cache, per the entries in
`sources.json` — upstream Microsoft repositories today. The example corpus this server's `examples`
tools below are designed against — [flatrick/dotnet-code-examples](https://github.com/flatrick/dotnet-code-examples)
— used to be authored in and bundled with this repository, needing no sync; it has since moved to
its own repository and, if these tools are built, would be added to `sources.json` and fetched like
any other source rather than bundled. The tool surface below still describes what querying it should
look like; the sync model it now needs is the same as every other entry.

Most sources are Git-backed, but a source can instead be checkout-less (`"checkout": false`) — see
[A source can be checkout-less](#a-source-can-be-checkout-less) below.

## Tool surface

```
── sources (fetched only) ────────────────────────────────────────────
list_sources()
    → first call of every MCP session, before any other dotnet-knowledge
      tool; state can change between sessions
    → per source: name, purpose, pinned commit, currently-synced ref and
      commit, fetchedAt, synced?, cacheDir, nextAction
    → nextAction: sync_source plus { name } when that source is not ready;
      tool: null when it is query-ready
    → nextStep is always present: inspect the chosen source's nextAction;
      omit sync_source ref for the pin, pass "head" only to accept drift

sync_source(name, ref?)
    → clones or fetches into the cache. Long-running by nature.
      ref omitted  → the commit in sources.json (the vouched-for pin)
      ref: "head"  → the branch named in sources.json — opts into drift
    → returns the resolved commit and the on-disk path
    → a source configured with apiPackages also downloads, verifies and
      normalizes each pinned NuGet package; supplements reports each
      package's id, version, verified sha512, frameworks and default

── API docs ──────────────────────────────────────────────────────────
framework?, on all four: which target framework of a source's pinned
    NuGet package supplement(s) to query — net472, net8.0, net9.0 or
    net10.0 — omitted selecting the cataloged default, net10.0. A
    package without the requested framework is left out, the rest
    answer, and packagesWithoutFramework names it. When no package in
    scope has the framework, the query is a framework_not_available
    error listing every framework in that scope, never an empty result;
    its defaultFramework is omitted when the packages' defaults differ.
    Rejected as invalid_request with source: "dotnet-api-docs", whose
    documentation is framework-neutral. Each NuGet entry in
    searchedSources names the framework queried, on all four tools and
    even when nothing matched. effectiveFramework, defaultFramework and
    availableFrameworks repeat it at the top level only when the query
    covers one package-bearing source whose packages agree on all three;
    otherwise they are omitted rather than naming one arbitrarily.
    source: "msbuild" returns them; source: "roslyn-api-docs" does not,
    because its packages ship different framework sets. list_sources
    reports each package's own default and available frameworks.

packagesWithoutFramework, on all four: present only when the requested
    framework left a package out — packageId and availableFrameworks for
    each. Empty results and lookup misses carry it too, because that is
    where an unreported omission would read as "this API does not exist".

skippedDeclarations, on all four: present only when the queried package
    corpus omits something the metadata reader could not model, and
    absent otherwise. declarations is the total; reasons is a capped
    histogram of the reader's messages with the declaration names
    collapsed, and reasonsArePartial states when the cap dropped one.
    A skipped declaration is indistinguishable from one that was never
    declared unless the payload says so — the same guarantee isPartial
    gives a capped result set, applied to the corpus itself.
    Two things are skippable, and a reason beginning "Attribute '...'
    was dropped" is the smaller one: the declaration is present and
    complete, and only that attribute is missing from its attribute
    list — so find_api_references may under-report that attribute while
    lookup_api still answers fully. Anything else means the declaration
    itself is absent. Attributes are the common case, because an enum
    argument from an unresolved assembly has no determinable width and
    this server never resolves one.

lookup_api(symbol, source?, framework?, limit?, cursor?)
    symbol: "SymbolFinder" | "SymbolFinder.FindCallersAsync"
    → a bare type name returns each matching member's name and signature
      only, across every matching type; naming a member ("Type.Member")
      returns that member's full documentation — summary, parameters,
      returns, and remarks
    → detail: "signatures" | "full" per match, because the tier is decided
      per source — one source resolving the string as a type must not
      collapse another source's member match, and a signatures-only
      answer is otherwise indistinguishable from a signatures-only
      decision
    → limit: 1-100, default 20, over one flat member sequence across all
      matched types; cursor: opaque, bound to the symbol and to the
      searched sources' revisions, so a cursor from before a
      re-synchronization is rejected rather than silently misread
    → resolvedTypeNames lists every type the symbol matched, so a caller
      can see the full matched set even when a page shows only some of
      their members

search_api(pattern, source?, framework?, limit?, cursor?)
    → candidate fully-qualified names ONLY, no bodies
    → pattern matches anywhere in the fully-qualified name: the whole
      name ("System.Text.Json.JsonSerializer"), a namespace segment in
      the middle of one ("Text" or "Json" in System.Text.Json.*), a
      namespace prefix, or the type name alone
    → namespaces match on complete segments, type names on any substring
    → matchedOn: "fullName" | "type" | "namespace" — so "every type in
      this namespace" is distinguishable from "types whose name contains
      this"
    → namespaceDepth, on a namespace match only: 0 for a type declared in
      the named namespace itself, 1 for one a namespace below it, and so
      on — the descendants always come back, and this is what separates
      them
search_api_text(query, source?, framework?, limit?, cursor?)
    query: a literal, case-insensitive substring — no regex, see
      "Searching API documentation text" below
    → searches summary, remarks, returns, value, param, typeparam and
      exception text, matched AFTER reference elements are resolved, so
      what was searched is what comes back
    → hits: the owning symbol ("Type" or "Type.Member"), which element
      matched ("summary", "param:name", …), and the matched text capped
      at 300 characters with isTruncated stating it — never bodies
    → limit: 1-100, default 20

find_api_references(symbol, kind?, exact?, source?, framework?, limit?,
    cursor?)
    symbol: a fully-qualified TYPE name — the thing being used
    kind: "parameter" | "return" | "base" | "interface" | "constraint" |
      "attribute"; omit for all
    exact: true for declarations naming the type itself, false for ones
      naming an expression parameterized by it; omit for both
    → declarations that use the type structurally, matched inside
      compound expressions: string[], out string, IEnumerable<string>
    → the type's own members count; its own header and, for an enum, its
      own constants do not
    → hits: owning symbol, kind, parameterName, the type expression as
      declared, isExact, and the C# signature
    → an "attribute" hit's typeExpression is the whole application text
      and attributeType the CLR name it resolves to; a "constraint"
      hit's parameterName is the constrained type parameter
    → symbol takes an attribute's CLR name: the suffix is resolved
      inside the application, so System.ObsoleteAttribute is what finds
      [System.Obsolete("…")]
    → note, when the namespace also holds the de-suffixed type: the
      siblingType whose applications were excluded, how many, and the
      call that reaches them
    → totals: per-kind counts over the WHOLE result set, not the page
    → limit: 1-100, default 20

── documentation ─────────────────────────────────────────────────────
search_docs(query, regex?, source?, limit?, cursor?)
    query: a literal substring; regex: true switches to full .NET
      regex, evaluated with the non-backtracking engine so no
      caller-supplied pattern can stall the server
    → hits: path, line, the matched line's text (capped at 300 with
      isTruncated stating it, as everywhere else), and a
      server-issued section heading path — no file bodies
    → searches every markdown source the tool supports (csharplang,
      nuget-docs, roslyn-wiki and vblang today; the supported set is
      configuration, not code — see the "markdown" field in
      sources.json); source restricts
    → limit: 1-100, default 20
    → a literal query matching nothing retries once against an HTML-entity/
      typography-decoded form; a hit set from that retry carries
      normalizationNote (not attempted when regex: true)
    → a hit carrying renderedFrom came from a document this server rendered
      rather than read verbatim (today a Microsoft Learn structured FAQ,
      renderedFrom "YamlMime:FAQ"); its path names a real file, but the
      line number indexes the rendering, not the file's bytes
    → skippedDocuments: present when a document that declared a renderable
      schema could not be read, naming it, the reason, and its source's
      provenance, rather than silently contributing no hits

get_doc(path, source, section?, limit?, cursor?)
    section: a heading path exactly as issued by a search hit or an
      outline entry ("Metadata > Ref fields", disambiguated when a
      heading text repeats) — callers round-trip it, never construct it
    → with section: that complete heading section, paged only when it
      is genuinely large
    → without: the whole document from its first content line — YAML
      front matter is metadata and is not returned
    → no size cap and no refusal; every page states whether more
      remains and carries the cursor for the next one
    → limit is a character budget, not an item count: 1000-50000,
      default 8000, snapped to a line boundary and never splitting
      a fenced code block or a table
    → a "path" or "section" that doesn't match exactly retries once against
      an HTML-entity/typography-decoded form; a response from that retry
      carries normalizationNote and reports the resolved value, not the
      request's own spelling
    → a response carrying renderedFrom is the server's rendering of a
      structured document (today a Microsoft Learn FAQ, whose sections and
      questions become headings), so startLine and endLine index that
      rendering rather than the file on disk; the FAQ's own title and
      metadata are identity rather than content and are not returned

get_doc_outline(path, source, limit?, cursor?)
    → limit: 1-500, default 100
    → the document's heading tree with section IDs, no bodies — the
      map an agent reads before spending context on content
    → a "path" that doesn't match exactly gets the same one-shot decoded
      retry, carrying normalizationNote
    → a Microsoft Learn structured FAQ has a heading tree even though the
      file is YAML: its sections are level 1 and its questions level 2,
      and the response carries renderedFrom

── examples (fetched, from flatrick/dotnet-code-examples) ─────────────
list_examples(kind?, language?, version?, feature?)
    kind: "project" | "script"
    → project manifest rows: version, feature, group folder, target projects,
      exclusion reasons
    → script manifest rows: scenario ID, Roslyn version, entry, applicable hosts,
      demonstrates, note

get_example(id, kind?, project?)
    → project example: source text; project selects the TFM/format twin and
      defaults to the net10 one, listing the alternatives available
    → script example: kind: "script", language: "C#",
      host: { name: "Roslyn", version: "5.6.0" }, entry, supportFiles,
      applicableHosts, and descriptor-backed behavior expectations
```

The example tools are a future server surface. Their build-time index must preserve the example
kind so a script scenario is never presented as a project/TFM feature row. For scripts,
`scenario.json` supplies the support-file list, applicable hosts, and verified behavior; the
dedicated `MANIFEST.md` table supplies discovery metadata and must agree with the descriptor.

### Why the search tools return names and locations rather than content

An agent pays for every token it receives. `search_api` returning fully-qualified names lets it
narrow for almost nothing and then spend context on a single `lookup_api`. The same reasoning makes
`search_docs` return `path:line` hits plus the single matched line rather than matched
files: one line per hit is the triage budget, and the agent decides what is worth reading. A search
tool that returns bodies turns one imprecise query into an unaffordable response.

### What `search_api` matches

An agent looking for an API arrives holding one of several things, and all of them are the same
question: a fully-qualified name copied from a compiler error, a namespace it wants the contents of,
a fragment it half-remembers from the middle of a namespace path, or a bare type name. `search_api`
must answer all four, because the caller cannot know in advance which kind of string it is holding —
and a search tool that silently returns nothing for one of them is worse than one that refuses, since
an empty result set reads as "no such API".

Listing a *type's* members is already covered: `lookup_api` with a bare type name returns every
member's signature. The gap is namespaces.

The layout keeps this cheap. Namespace directories are flat — one directory per complete namespace
(`xml/System.Text.Json/`), never nested — so a namespace segment, a run of segments, and a whole-name
match are all operations on a directory name already in hand.

**The two sides of a name match differently, and deliberately.** A type name matches on any
substring, because `Concurrent` must keep finding `ConcurrentDictionary`. A namespace matches only on
complete dot-separated segments, because the alternative has an unacceptable blast radius: a raw
`Contains` over the joined name makes `search_api("Json")` mean "every type in `System.Text.Json`" as
well as "types named `*Json*`", and `Jso` mean it too, against a limit of 100. Whole-segment matching
keeps `Json` naming the namespace — a question worth answering — while `Jso` stays what it almost
certainly was, a type-name fragment.

Even so, `Json` legitimately matches both ways, which is why every item carries `matchedOn`. An agent
that asked for a type name and received a namespace's entire contents has been answered a question it
did not ask, and it cannot tell without being told. `fullName` outranks `type`, which outranks
`namespace`, so the most specific reading an item supports is the one reported; a multi-segment run
reaching the type name is `fullName`, while a single segment equal to the type name is just `type`
spelled exactly.

**A namespace pattern always returns descendants, and says how far down each one is.**
`Microsoft.CSharp` names `Microsoft.CSharp.RuntimeBinder.Binder` as well as
`Microsoft.CSharp.CSharpCodeProvider`, and that is the right default — an agent naming a namespace
almost always wants what is under it, and silently excluding sub-namespaces would be a plausible
absence. But where a root is large and its direct contents are small, `System` above all, the
handful of types actually declared there is otherwise unreachable. `namespaceDepth` reports the
distinction the match already computed: 0 for a direct member, higher for a descendant. Reporting
rather than filtering keeps the tool's surface at one pattern, and narrowing a page already in hand
costs the caller nothing.

### Searching API documentation text

"Which API mentions this behavior?" is the question an agent asks when it knows what it needs and not
what it is called, and it is the one shape `lookup_api` structurally cannot serve, because it takes
the name as input. `search_api_text` answers it.

Text-searching `cacheDir` also answers it, and that remains a reason `list_sources` returns the path.
It is not a substitute: the escape hatch assumes the caller can run a process on the machine holding
the cache, which is true of a local coding agent and false of a sandboxed one or of any client
talking to a server hosted elsewhere.

**Every documented element is searchable**, remarks included. Leaving the largest and least specific
text out would keep responses smaller and would answer "no" to questions whose answer is in the
corpus — a plausible absence, which this server treats as the dangerous failure. Noise is handled
where it does no harm instead: each hit names the element it matched, so a caller can tell a summary
hit from a remarks hit and narrow without a second round trip.

**Matching runs on rendered text, not on the raw file.** A phrase like "value into a System.String"
exists only once a `<see cref>` has been resolved; in the file, an element sits in the middle of it.
Searching the raw XML would miss it, and would also match attribute noise no reader ever sees.

That forces the scan to be a two-phase one, because parsing 460 MB of XML per query is not
affordable and reading it is: a parallel raw-text prefilter rejects almost every file, and only
survivors are parsed and rendered. The prefilter tests **the longest whitespace-delimited token of
the query**, never the whole query, and that is a correctness requirement rather than a heuristic.
Every word of the rendered text comes from somewhere in the raw file — a text node copied verbatim,
or the attribute a rendered symbol name is built from — so a single token is a sound superset, while
the whole phrase is not.

**This is also why the tool takes a literal substring and not a regex**, unlike
`search_docs`. No cheap prefilter is a sound superset of an arbitrary pattern, so regex
would mean parsing the entire corpus per query or silently missing matches, and a search tool that
silently misses is the failure mode this server exists to avoid.

Measured on the pinned corpus: a full scan of 11,359 files costs about 0.5-0.7 s in parallel against
2.1 s serially, and a query answers end to end through the MCP host in roughly 0.7-3.6 s depending on
how many files survive to be parsed. No index is needed, and adding one would put a build step
between a sync and a correct answer.

Hits are deduplicated on symbol, element and text. Overloads each carry their own `Docs` under one
`MemberName`, so identical prose on `Create(a)` and `Create(a, b)` would otherwise arrive as
repeated hits a caller cannot tell apart; prose that genuinely differs between overloads survives,
because the text is part of the key.

### Structural references are a different question from prose

`search_api_text` answers "which docs mention this type". `find_api_references` answers "which
declarations use it" — a parameter, a return, a base class, an interface list, a generic
constraint, an attribute application. Measured on the pinned corpus, the two differ by an order of
magnitude for a popular type: `System.String` has roughly 2,000 prose references and over 18,000
structural ones. Merging them would produce a result serving neither question.

**A constraint and an attribute are structural uses that live outside the signature.**
`where TContext : JsonSerializerContext` says a type is a required capability, which is exactly the
relationship someone asking "what uses this" wants, and it sits in a `TypeParameter` rather than in
`Base`; members carry type parameters too, so generic methods are read the same way generic types
are. Interface constraints count alongside base-type ones — `dotnet-api-docs` carries four times as
many of them, and reading only `BaseTypeName` would report a plausible absence.

Attributes are the one place where the volume is worth watching, and it lands where it should.
Measured on the pinned `dotnet-api-docs`, `System.String` gains 11 attribute hits against 18,277
structural ones, `System.Type` 1, and `System.IO.Stream` and `System.IDisposable` none; the large
numbers belong to types that really are applied everywhere — 6,507 for
`System.Runtime.CompilerServices.Nullable`, 1,349 for `System.Obsolete` — where totals and the
cursor say so. Two things keep it there: only a declaration's own `<Attributes>` is read, never a
parameter's, and a `FrameworkAlternate` variant rendering to identical text is one application
recorded twice, so it is reported once.

ECMA XML records an application in its C# short form — `[System.Obsolete("…")]`, not
`ObsoleteAttribute` — so `typeExpression` carries the whole application text, arguments included,
and `isExact` is decided against the attribute being applied. That separates "decorated with this
attribute" from "this type named inside its arguments", which is the common case for a
`typeof(…)` argument.

**The elided suffix is resolved inside an application, and only there.** `symbol` takes the CLR
name, because that is the name an agent holds: it wrote `[Obsolete]` in source and looks up
`ObsoleteAttribute`. Left unresolved the question has no good answer in either direction —
`System.ObsoleteAttribute` returned nothing against 1,349 applications, a plausible absence, while
`System.Text.Json.Serialization.JsonConverter` returned the nine applications of
`JsonConverterAttribute`, a wrong answer about an unrelated abstract class. `attributeType` carries
the resolved identity beside the spelling, so a caller never has to know which of the two it is
holding.

A name in an application can only be an attribute type, which is what makes the reading decidable
there; the same name in a parameter, a return, a base list, or a constraint means the class it
spells, so the rule stops at the application's boundary. Existence decides it, exactly as C# does
and exactly as every other symbol in this service resolves — a `<Namespace>/<Type>Attribute.xml`
beside the document asked about. The file prefilter has to accept the short form too, or a document
that applies the attribute is never opened and the resolution is never reached.

**A colliding pair is excluded and named, never silently merged.** 617 `*Attribute.xml` documents
sit in the pinned corpus and 78 of them have a de-suffixed namesake, so this is not a corner case.
A query for `Foo` returns references to `Foo`; applications of `FooAttribute` belong to a different
type, and counting them would give a wrong `attribute` total to any caller filtering on `kind`
alone. Excluding them without a word would rebuild the plausible absence, so the response carries
`note` — the sibling's name, how many applications it holds, and the call that reaches them.
`lookup_api`'s `member_not_found` envelope is the precedent: name the next call rather than guess
which reading was meant. For the 539 attribute types with no namesake there is no ambiguity and the
caller simply gets the hits.

**Matching is on type-name boundaries, not equality and not substring.** A parameter is far more
often `System.String[]`, `System.String&`, or `IEnumerable<System.String>` than a bare
`System.String`, so equality would miss every `params string[]` and every `out string` — absences
that read as facts. A plain substring test would instead match `System.StringComparer`. The
occurrence therefore has to sit on boundaries: not preceded or followed by a character that
continues an identifier, a dotted path, or a `+` nested-type separator.

The prefilter can be the whole symbol here, unlike the prose search. A structural reference spells
the type out in an attribute or element with no rendering step in between, so the raw file text is
guaranteed to contain it.

**`kind` says where a reference sits, not what the type is to it.** A class implementing
`IComparer<string>` is an `interface` hit for `System.String`. `isExact` carries that distinction —
true when the declaration names the type itself, false when it names an expression parameterized by
it — and `exact` filters on it, because "what derives from `Stream`" and "what has a base
parameterized by `Stream`" are different questions. `typeExpression` still carries the expression as
declared, so a caller can see *how* it was parameterized.

**A type's own members are uses of it; its own header is not.** `MSBuildWorkspace` is returned only
by its own static `Create` overloads, so leaving them out would answer "nothing returns this". The
header — base, interfaces, constraints and attributes — says what the type is, as in
`IEquatable<Self>`, not what uses it. An enum's constants are left out too: both backends record each
one as returning the enum, so an enum would be buried under its own values.
The tool description states both exclusions. The header is recognized by the declared full name, so a
generic type asked for without its type arguments (`System.Numerics.Vector`) still reports the
header of `Vector<T>`.

**Totals cover the whole result set, before `kind` narrows it.** A widely-used type has tens of
thousands of references, and paginating them twenty at a time is a way of not saying so; a caller
asking only about parameters can still see that five hundred types implement the interface.

Query cost is 0.7-1.8 s against the whole corpus, so this needs no index either.

### Text is normalized at the read, and budgeted at the payload

`DocumentationText` is one seam with two stages, and which stage a rule belongs to is not a matter
of taste.

**Normalization runs where text is read from a source**, before anything matches against it:
references resolved, the source's own line wrapping folded away, `"To be added."` recognized as the
placeholder it is. It has to run there, because `search_api_text` matches the same string it later
returns — that is the only reason it can find a phrase spanning a resolved reference. Normalizing on
the way out instead would make the text searched and the text shown two different strings, which is
the defect the reference renderer was written to fix, reintroduced one layer up.

**Budgeting runs at the payload**, after matching and paging. It has to run there for the mirror
reason: capping text before a match would drop every hit past the cap and report nothing, a
plausible absence rather than a visible failure.

Two consequences worth stating, because both were inconsistencies before the seam existed:

- **A reference renders the same regardless of how upstream wrote it.** ECMA XML's
  `<see cref="T:System.String"/>` and MSDocs markdown's `<xref:System.String>` both become
  `System.String`, which is also what `lookup_api` accepts back. The xref form carries presentation
  the symbol does not — a `?displayProperty=` query, a `*` naming an overload group, percent-encoded
  punctuation — and all of it is stripped.
- **Truncation is reported, never marked.** One budget, one contract: the text is cut and
  `isTruncated` says so. An ellipsis in the text cannot be told from one the source itself wrote,
  and forces a caller to parse prose to learn a fact the payload should carry.

Whitespace folding is skipped for markdown-bodied documentation, where line structure is content:
collapsing it would run a fenced code block onto one line. That is why the rule is a parameter of
normalization rather than a property of it.

### Sections are the retrieval unit for language docs

A line range returns what the caller guessed; a heading section — the heading and everything until
the next heading of the same or higher level — is complete by construction. Section IDs are
therefore heading paths issued by the server and round-tripped verbatim, in the same spirit as
cursors. Sections are also the floor: markdown gives a paragraph no identity, so paragraph-level
IDs would be synthetic and churn with every upstream edit. Heading extraction uses Markdig's AST
rather than hand-rolled scanning, because a heading is only a heading outside a code fence and both
ATX and setext forms occur in these repositories.

These tools must stand alone for a sandboxed agent. The `cacheDir` escape hatch assumes the caller
can reach the per-user cache with its own tools; an agent confined to its workspace cannot, and for
it a structured search that falls short has no fallback.

### Roslyn API coverage is a Git checkout plus pinned packages

`roslyn-api-docs` publishes documentation for the Roslyn packages Microsoft documents there, and
that set stops short of the packages an agent actually references.
So the source carries a second half: `sources.json` pins one NuGet package per `apiPackages` entry —
`Microsoft.CodeAnalysis.Workspaces.MSBuild` and `Microsoft.CodeAnalysis.Features`, both 5.3.0
today — by id, version and SHA-512, and `sync_source` downloads each, verifies the hash before
opening the archive, and normalizes each `lib/<framework>/` assembly-and-XML pair into a
deterministic corpus of its own.
A package is never loaded or executed: signatures come from `System.Reflection.Metadata` and prose
from the compiler-emitted XML, joined on the ECMA documentation ID they share.

A compiler-emitted XML file documents one assembly per target framework, so unlike the
framework-neutral repository documentation the supplement has as many API surfaces as the package
has TFMs. That is what `framework` selects, and why every API result states the one it queried
rather than leaving the caller to assume.

Where the two halves document the same declaration, the repository wins: it is the curated,
human-reviewed text, and the package's compiler XML is what fills the gaps around it. Merging is by
canonical ECMA identity rather than by display name, so a package-only member of a repository-known
type survives beside repository members of the same type, and one declaration is never counted
twice against a page's limit. Every match carries its own provenance, so which half answered is
always visible.

Both halves are one generation. `sync_source` publishes the Git checkout and the normalized
supplements together or not at all, and a query reads a complete old generation or a complete new
one — never a checkout paired with a half-built corpus. A configured supplement that is missing
makes the whole source unsynchronized, because a source that answers from one half while silently
missing the other is exactly the plausible absence this server exists to avoid.

For the same reason, a lookup that found nothing reports the coverage it actually searched — the
sources, each package's framework among them, and the frameworks available when the packages agree
on them — and says the name may be invalid *or* outside that coverage. It does not send the caller
to `search_api`: that tool searches the same coverage, so the referral would promise a completeness
neither tool has.

### A source can be checkout-less

`apiPackages` is not only a supplement to a Git checkout. A source declared with `"checkout": false`
has no `url`/`pin`/`head`/`sparse` at all — `sync_source` never clones anything for it — and answers
entirely from its own `apiPackages`, each read straight from the package's own bundled
`lib/<framework>/<Assembly>.xml`. `msbuild` is one: `Microsoft.Build`, `Microsoft.Build.Framework`,
`Microsoft.Build.Utilities.Core` and `Microsoft.Build.Tasks.Core` each ship their own XML doc file,
need no curated repository text to fill gaps around, and are versioned on their own schedule,
unrelated to any other source's. Each package still carries `cohort: false` in that case, marking it
as independently versioned rather than required to share one manifest-agreed version with its
source's other packages, the way `roslyn-api-docs`'s cohort packages do. The four happen to agree on
`(EffectiveFramework, DefaultFramework, AvailableFrameworks)` today, since they ship on one MSBuild
release train — the day one of them diverges, the agreement check below withholds the top-level triple
for `msbuild` too.

Packages never have to agree on that triple, not even within one source or one cohort. A query
reports top-level `effectiveFramework`/`defaultFramework`/`availableFrameworks` only when it covers
exactly one package-bearing source and every package in it has the same three values. A package left
out for lacking the requested framework still counts, so leaving it out never makes the triple
appear. Otherwise the fields are omitted instead of picking one arbitrarily, and the query still
succeeds. Two cases reach that today: an unfiltered query, which spans both `roslyn-api-docs` and
`msbuild`, and a query scoped to `source: "roslyn-api-docs"`, whose two packages share a version but
not a framework set (`Microsoft.CodeAnalysis.Features` has no `net472` build;
`Microsoft.CodeAnalysis.Workspaces.MSBuild` does). Scoping with `source: "msbuild"` does return the
triple. Nothing is lost when it is absent: every NuGet entry in `searchedSources`, and the
provenance of every match from a package, carries its own `framework`, and `list_sources` reports
each package's default and available frameworks. Only the misleading single-valued rollup is
withheld.

## The provenance envelope

Every payload — from every tool, including cached ones — carries:

```json
"source": {
  "repo": "dotnet/csharplang",
  "ref": "pinned",
  "commit": "36796924c898eb698d983b921001fa00cf689d9b",
  "fetchedAt": "2026-07-26T09:12:44Z"
}
```

`ref` is `"pinned"` or `"head:<branch>"`. It is never absent and never inferred.

API results carry a discriminated envelope instead, because a package revision and a Git revision
are not the same kind of fact and neither can be written in the other's fields. `kind: "git"` is the
envelope above; `kind: "nuget"` names the package, version, verified `sha512`, feed and framework:

```json
"source": {
  "kind": "nuget",
  "packageId": "Microsoft.CodeAnalysis.Workspaces.MSBuild",
  "version": "5.3.0",
  "sha512": "eA4Xuxeic…",
  "feed": "https://api.nuget.org/v3/index.json",
  "framework": "net10.0",
  "fetchedAt": "2026-08-12T18:04:11Z"
}
```

A pagination cursor binds every participating revision — each source's Git commit, each package's
version and hash — the requested `source` and the canonical framework, so re-synchronizing or
switching source or framework mid-page rejects the cursor rather than silently paging a different
result set.

When one response contains matches from both API repositories, each match carries its own source
envelope; provenance is never collapsed into one ambiguous top-level revision.

`list_sources` does not recursively measure cache size. The largest source is expensive enough that
walking it can make this cheap status call look hung; synchronization state and provenance are the
contract that query correctness depends on.

**This is the server's central correctness obligation, not a nicety.** The reason to prefer a local
lookup over a web search is that the answer is tied to a known revision. Once a caller can request
`head`, an unlabeled answer forfeits exactly that property — it becomes a web search with worse
coverage. An agent will not consult a sidecar or a log, so provenance travels in-band with the data
it describes.

## Sync is explicit, never implicit

A query tool must **never** trigger a download. `dotnet-api-docs` is large enough that a first-run
clone is measured in minutes, which means:

- an implicit sync inside a query blows the client's tool timeout, and
- a partially-completed one returns thin results that look like real answers — a symbol "not found"
  because its file has not arrived yet.

The second failure is the dangerous one, because nothing about it looks like an error. So: query
tools check for the source and fail fast, and the failure message names the remedy in imperative
form, because the reader is an LLM.

An API query with no `source` restriction requires every API-docs source to be synchronized.
It never searches only the available subset, because an incomplete result set looks authoritative.
All four API tools accept `source`, and a query that names one requires only that source.

```json
{
  "error": "source_not_synced",
  "message": "csharplang is not synced. Call sync_source(name: \"csharplang\") first.",
  "source": "csharplang"
}
```

## The cache lives outside any repository

Default location, overridable with `DOTNET_KNOWLEDGE_CACHE`:

- Windows — `%LOCALAPPDATA%\dotnet-knowledge\sources\<name>\`
- Linux — `$XDG_DATA_HOME/dotnet-knowledge/sources/<name>/` (or `~/.local/share/...`)
- macOS — `~/Library/Application Support/dotnet-knowledge/sources/<name>/`

The user *data* directory, not the XDG cache directory, deliberately: a synced pin must survive
cache cleaners, because query tools treat an absent source as "call `sync_source`", never as
something to refetch silently ([`docs/decisions.md`](../decisions.md)).

One download then serves every repository and every git worktree on the machine. That is the
concrete advantage over the git-submodule arrangement this replaces, where the content was
per-clone and every new worktree needed its own `git submodule update --init`.

**`list_sources` must return `cacheDir`.** Structured lookup will not cover every need — the corpus
itself was sourced by grepping the raw proposal trees — and an agent has no other way to learn where
those trees are. Returning the path preserves `rg` as an escape hatch instead of quietly removing a
capability the tools do not replace.

## Fetching

Use a blobless, sparse, single-branch clone; the `sparse` array in `sources.json` names the paths
each source's tools actually read. `src/DotNetKnowledge.Mcp/Sources/SourceSynchronizer.cs` implements
exactly this:

```
git clone --filter=blob:none --no-checkout --sparse <url> <dir>
git -C <dir> sparse-checkout set <paths...>
git -C <dir> fetch --depth 1 origin <pin-or-head>
git -C <dir> checkout --force --detach FETCH_HEAD
```

The checkout is forced so that a resumed download regains files an earlier attempt could not create.

On Windows every Git command runs with `-c core.longpaths=true`, because the cache folder and an
upstream file name together pass 259 characters in an ordinary user profile. No Git configuration
outside the cache is written. Git still rejects a cache folder that is itself too deep. `sync_source`
then names the length as the cause, which it does only after checking that Git cannot use the path or
that every missing file is over the limit:

```json
{
  "error": "sync_failed",
  "cause": "path_too_long",
  "message": "Git cannot use a repository this deep in the cache folder. Example, 221 characters: … Set the DOTNET_KNOWLEDGE_CACHE environment variable to a shorter folder, restart the server, and call sync_source again.",
  "source": "csharplang",
  "path": "…",
  "pathLength": 221
}
```

Any other failed sync is `sync_failed` without `cause`.

A package supplement is fetched over the feed's NuGet v3 `PackageBaseAddress` resource, HTTPS only
and never through the machine's NuGet configuration or global package folder, so what the server
answers from is the archive whose hash `sources.json` vouches for rather than whatever a local cache
happens to hold under that id and version.

## Naming, against dotnet-mcp

Agents commonly load both servers. The split is clean — `dotnet-mcp` analyses *the user's solution*,
this serves *reference material* — but the names must not blur it. `find_symbols` (their code) beside
`search_api` (the BCL) reads fine. Watch `find_symbol_source` against `lookup_api`: both can be read
as "where is this defined". Keep `api` in every tool name that answers about the BCL or Roslyn.
