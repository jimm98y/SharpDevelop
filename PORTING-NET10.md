# Porting SharpDevelop to .NET 10

Working notes for the `net10-port` branch. The motivation is ARM64: the legacy build
cannot run on Windows on ARM (see [Why the old build fails](#why-the-old-build-fails)).

## Status

**The IDE starts. The main workbench window opens on .NET 10, natively on ARM64.**

**57 of the 78 projects in `SharpDevelop.sln` are converted and building on
`net10.0-windows`; 21 remain.**

Count against the *solution*, not the file tree. The tree holds ~149 `.csproj` files, but
only 78 are in `SharpDevelop.sln` - the rest are abandoned (ClassDiagram, which still
targets the long-removed `ICSharpCode.SharpDevelop.Dom` type system; `ICSharpCode.Data.DemoApp`;
`WorkflowDesigner`; various sample apps). Do not port them.

| Converted and building | |
| --- | --- |
| Bootstrap | `UpdateAssemblyInfo` (targets plain `net10.0`) |
| Core | `ICSharpCode.Core`, `ICSharpCode.Core.Presentation`, `ICSharpCode.Core.WinForms`, `ICSharpCode.SharpDevelop.Widgets` |
| Libraries | `Mono.Cecil`, `ICSharpCode.NRefactory{,.CSharp,.CSharp.Refactoring,.Cecil,.Xml}`, `ICSharpCode.AvalonEdit`, `ICSharpCode.TreeView`, `AvalonDock` |
| IDE | `ICSharpCode.SharpDevelop` (the 1.2M-line core), `SharpDevelop.exe` |
| Add-ins | `AvalonEdit.AddIn` (editor), `CSharpBinding` (minus designer integration) |
| DisplayBindings | `XmlEditor`, `HexEditor`, `SettingsEditor`, `IconEditor`, `ResourceEditor`, `WpfDesign.AddIn`, and the 6-project `ICSharpCode.Data` cluster |
| WpfDesigner submodule | `WpfDesign`, `WpfDesign.XamlDom`, `WpfDesign.Designer` |
| FormsDesigner | `FormsDesigner` plus CSharpBinding's designer integration, restored |
| BackendBindings | `WixBinding`, `XamlBinding`, `CppBinding`, `FSharpBinding`, `Scripting`, `AspNet.Mvc` |
| VersionControl | `GitAddIn` |
| Analysis | `UnitTesting`, `CodeCoverage`, `CodeAnalysis`, `CodeQuality`, `SourceAnalysis`, `MachineSpecifications` |
| Misc | `SearchAndReplace`, `TextTemplating`, `StartPage`, `HelpViewer`, `AddinScout`, `FiletypeRegisterer`, `RegExpTk`, `Reporting` (+`.Addin`) |
| Libraries | `ICSharpCode.Decompiler`, `ICSharpCode.Build.Tasks` |

**MSBuild toolset registration is done.** `SharpDevelopMain.RegisterMSBuild` locates the
newest installed .NET SDK via `Microsoft.Build.Locator` and registers it as the
in-process toolset. Verified: `$(MSBuildToolsPath)` resolves to
`C:\Program Files\dotnet\sdk\10.0.303`, `Microsoft.CSharp.targets` imports (24 imports
resolved), and the `CoreCompile` target is present. In the running IDE,
`Microsoft.Build.dll` loads from the SDK directory rather than `bin\`.

The type-system cache under `%TEMP%\SharpDevelop5.2\` is verified working in both
directions - written on first open, read back on the next run.

*Loading* a solution is now unblocked. *Building* one is a separate question — the
`BuildWorker*` projects are not converted yet, and building a .NET Framework project
still needs targeting packs that may not be installed.

## Build

```
dotnet build src/Main/SharpDevelop/SharpDevelop.csproj -c Debug
bin/SharpDevelop.exe
```

`UpdateAssemblyInfo` must run once to generate `src/Main/GlobalAssemblyInfo.cs`
(it is git-ignored, and every project links it):

```
dotnet build src/Tools/UpdateAssemblyInfo/UpdateAssemblyInfo.csproj -c Debug
src/Tools/UpdateAssemblyInfo/bin/Debug/UpdateAssemblyInfo.exe
```

## Why the old build fails

`debugbuild.bat` hardcodes `%PROGRAMFILES(x86)%\MSBuild\12.0` (VS 2013). Even pointed at
a current MSBuild, on ARM64 it fails with:

- missing .NET Framework 4.0 targeting packs,
- `resgen.exe` resolved from `WinSDK-NetFx35Tools-**x86**` (Windows SDK 8.0A) — x86-only
  legacy tooling with no ARM64 equivalent,
- a cascade from `UpdateAssemblyInfo` failing to build, leaving `GlobalAssemblyInfo.cs`
  missing for every project.

## Approach

Projects are converted bottom-up through the `ProjectReference` graph (9 levels, no
cycles; `tools/net10-port/depgraph.ps1` emits the order) using
`tools/net10-port/convert.ps1`, which rewrites a legacy MSBuild-2003 project as
SDK-style and classifies every `<Reference>` as implicit / NuGet package / no-equivalent.
Each converted project keeps a `.csproj.legacy` backup, and the converter can re-run
from it with `-Force`.

Legacy projects do **not** import `Microsoft.Common.props`, so `Directory.Build.props`
only affects already-converted projects. That is deliberate: it lets the migration
proceed project-by-project without disturbing the rest.

- `Directory.Build.props` — shared TFM, signing, `LangVersion`, framework-compat packages.
- `Directory.Build.targets` — settings that must *append* to per-project values
  (`NoWarn`, `DefineConstants`); `Directory.Build.props` cannot do this, because a
  project declaring its own `<NoWarn>` would clobber the shared value.

### Gotchas worth remembering

- **`LangVersion` is pinned to 12.0.** C# 13/14 made `field` a contextual keyword inside
  property accessors, which collides with locals named `field` in this 2013-era code.
- **`NET_4_5` must be defined.** NRefactory's `EmptyList<T>` only implements
  `IReadOnlyList<T>` under that symbol; without it, core fails with confusing
  `IReadOnlyCollection` conversion errors.
- **`Accessibility` is now ambiguous.** .NET 10 surfaces an `Accessibility` COM interop
  namespace via WinForms, colliding with NRefactory's enum. Fix with a using-alias
  declared *inside* the namespace — a file-scope alias raises CS0576.
- **`WFO1000`/`WFO1001` are errors by default** in the modern WinForms SDK and fire all
  over this control code; demoted in `Directory.Build.targets`.
- **Per-project signing keys must survive conversion.** NRefactory and AvalonEdit sign
  with their own `.snk` and grant `InternalsVisibleTo` against it.
- **AvalonEdit must define `NREFACTORY`.** The legacy project selected this via
  `Platform=WithNRefactory`; without it you get ambiguous `ISegment`/`ITextSource`.
- **`OutputType` is often declared only in per-configuration groups.** Losing it silently
  turns `SharpDevelop.exe` into a class library that still "builds fine".
- **`SharpDevelop.exe` sets `GenerateDependencyFile=false`.** Projects that build into the
  shared `bin\` are omitted from the generated `deps.json`, and the host then refuses to
  load them (`FileNotFoundException: ICSharpCode.Core`). With no `deps.json`, the host
  probes the application directory — which is what this flat, plugin-host layout expects.
- **Do not set `<Private>False</Private>` on third-party `<Reference>`s** (e.g. log4net):
  they are not in any framework or package and must be copied to the output.
- **Icon bundles had to be regenerated.** `BitmapResources.resources` stored each icon as
  a BinaryFormatter-serialized `System.Drawing.Bitmap`; BinaryFormatter is removed in
  .NET 9+ and no config switch brings it back, so *every* icon lookup failed
  (`Resource not found : PadIcons.FileBrowser`, thrown while building the main menu).
  `tools/net10-port/BuildBitmapResources` regenerates the bundle from the same
  `BitmapResources.res` listing, storing raw PNG bytes — a primitive resource type that
  needs no serializer. Decoding happens in the two consumers
  (`PresentationResourceService`, `WinFormsResourceService`), keeping `ICSharpCode.Core`
  free of any imaging dependency. Regenerate with:

  ```
  dotnet run --project tools/net10-port/BuildBitmapResources -- \
      data/resources/image/BitmapResources/BitmapResources.res \
      src/Main/SharpDevelop/Resources/BitmapResources.resources
  ```

  Any *add-in* that ships its own `<BitmapResources>` bundle will need the same
  treatment. The original file is kept as `BitmapResources.resources.binaryformatter-backup`.
- **`[Serializable]` losses break the DOM cache.** `NRefactory.Utils.FastSerializer`
  rejects any type in the object graph that is not `[Serializable]`, and modern .NET
  dropped the attribute from types that still had it on .NET Framework.
  `XmlDocumentationProvider` stored a whole `Encoding` instance, so writing the type-system
  cache failed for every parsed assembly with
  `SerializationException: Type System.Text.UTF8Encoding is not [Serializable]` (thrown on
  a background thread from `AssemblyParserService.SaveToCache`, so it surfaced as a pile of
  unhandled-exception boxes the moment a project was opened). Fixed by storing the code
  page and rebuilding the `Encoding` on demand. Expect the same shape of failure elsewhere
  in the cached graph: the fix is to serialize a primitive and rehydrate, not to try to
  make the framework type serializable.
- **`System.Design` still exists on .NET 10 - FormsDesigner is a retarget, not a rewrite.**
  This contradicts the original assessment in this file and is worth stating plainly.
  `System.Design.dll`, `System.Drawing.Design.dll` and `System.Windows.Forms.Design.dll`
  all ship in `Microsoft.WindowsDesktop.App` with `Profile="WindowsForms"`, so
  `UseWindowsForms` pulls them in implicitly. They are NOT PlatformNotSupported stubs:
  a probe against the real runtime confirmed `DesignSurface` loads a `Form`, resolves a
  genuine `ButtonBaseDesigner`, produces a live `DesignerFrame` view that renders into a
  window, and round-trips through `CodeDomComponentSerializationService`.
  FormsDesigner compiles with **zero** source changes. `convert.ps1` used to classify
  `System.Design` as removed-with-no-equivalent; that was wrong and is fixed.
- **Cross-add-in assembly references need `requirePreload`.** An add-in that references
  another add-in's assembly (CSharpBinding -> FormsDesigner, WixBinding -> FormsDesigner)
  does not copy it locally (`<Private>False</Private>`), and the two live in different
  `AddIns\` directories. On .NET Framework the LoadFrom context papered over this; on
  .NET it does not, and you get
  `FileNotFoundException: Could not load file or assembly 'FormsDesigner'` from
  `Runtime.Load`. The fix is SharpDevelop's own mechanism - declare
  `<Dependency addin = "X" requirePreload = "true"/>` in the manifest so the dependency's
  assembly is loaded first and `AssemblyLocator` can serve it from the Load context.
- **`DisableTransitiveProjectReferences` must be on.** Legacy MSBuild did not flow
  ProjectReferences to consumers, so every legacy project already lists what it uses.
  SDK-style projects DO flow them, and `<Private>False</Private>` only suppresses the
  copy for the *direct* reference - transitive ones are still copied. Every add-in output
  directory was filling with duplicate copies of Core, NRefactory, AvalonEdit and Cecil,
  which is how type-identity bugs get into a plugin host. Set in `Directory.Build.props`.
  Note the SDK does not delete files it merely stopped copying: clear stale add-in
  output directories once after changing this.
- **Add-ins must not be signed by default.** 82 of the 86 legacy add-in projects do not
  set `SignAssembly`, and signing them breaks unqualified
  `InternalsVisibleTo("X.Tests")` with CS1726 (XmlEditor hits this). `Directory.Build.props`
  now scopes signing by path; the four that opt in (FormsDesigner, HexEditor,
  Profiler.Controller, Profiler.Tests) declare it in the project body, which still wins
  because the props file is imported first.
- **Wildcard `AssemblyVersion` vs determinism.** 41 legacy `AssemblyInfo.cs` files still
  use `[assembly: AssemblyVersion("1.0.*")]`, which CS8357 rejects under the tree-wide
  `Deterministic=true`. Several are in submodules (WpfDesigner's `GlobalAssemblyInfo.cs`
  is `"5.1.*"`), where editing means upstreaming. `convert.ps1` now scans a project's
  sources and emits `<Deterministic>false</Deterministic>` for just those projects.
- **`System.Drawing` is only implicit with `UseWindowsForms`.** A plain class library
  that draws needs the `System.Drawing.Common` package or every GDI+ type fails CS1069.
  `convert.ps1` handles this.
- **Some packages can only be found by reading the sources.** `System.Data.SqlClient` was
  part of `System.Data` on .NET Framework, so it never appears as a `<Reference>`.
  `convert.ps1` scans compiled sources for the namespace and adds the package. The
  like-named package is used deliberately over `Microsoft.Data.SqlClient`, which renames
  the namespace *and* defaults `Encrypt=True` - a behaviour change to users' existing
  connection strings.
- **MSBuild must be `ExcludeAssets="runtime"`.** This is the non-obvious half of the
  locator work. MSBuild's targets and tasks are versioned together with the SDK that
  ships them, so a `Microsoft.Build.dll` copied into `bin\` by the PackageReference is
  loaded first and then fails to match the located SDK's targets — making
  `MSBuildLocator` a silent no-op. The package refs in `ICSharpCode.SharpDevelop.csproj`
  and `SharpDevelop.csproj` are therefore compile-time only; only
  `Microsoft.Build.Locator.dll` ships to `bin\`. Check with:
  `ls bin/ | grep -E "Microsoft.Build|Microsoft.NET.StringTools"` — anything beyond
  `Microsoft.Build.Locator.dll` means the runtime assets leaked back in. Do not grep for
  `Microsoft.Build` alone: the transitive `Microsoft.NET.StringTools.dll` does not match
  that pattern, and a stale copy of it produces a baffling
  `MissingMethodException: Microsoft.NET.StringTools.SpanBasedStringBuilder.Equals` the
  moment a real project is evaluated. Stale copies are NOT removed by an incremental
  build - delete them by hand once.
- **Registration must not use `LoggingService`.** It runs before the splash screen, and
  touching `LoggingService` there loads `ICSharpCode.Core` + log4net early — the very
  thing the comment in `Run()` warns about. The outcome is stashed in a static and
  reported from `RunApplication()` once logging is up.
- **MSBuild tools version is `"Current"`.** Historical values such as `"4.0"` throw
  `InvalidProjectFileException`. Centralised as `MSBuildBasedProject.DefaultToolsVersion`.
- **Add-in deployment hooks must survive conversion.** Most add-ins self-deploy by
  building straight into `AddIns/<Category>/<Name>/`, but a few (including the core
  `ICSharpCode.SharpDevelop.addin`) copy their manifest via an imported
  `PostBuildEvent.proj`. Those hooked `$(PrepareForRunDependsOn)`, which no longer works
  from an SDK-style project — the SDK targets are imported *after* the project body and
  overwrite it. Rewritten to use `AfterTargets="Build"`.
- **`DistinctBy` was removed from `SharpDevelopExtensions`.** .NET 6 added
  `Enumerable.DistinctBy` with identical semantics, making every call site ambiguous.

## Features removed so far

Each is a genuine .NET-platform removal, not a shortcut. All are annotated at the call
site.

| Feature | Why | Where |
| --- | --- | --- |
| Add Web Reference (ASMX) | `System.Web.Services.Discovery` removed | excluded in `ICSharpCode.SharpDevelop.csproj`; menu commands stubbed in `ReferenceFolderNodeCommands.cs` |
| Add Service Reference (WCF) | `System.ServiceModel` metadata + `svcutil` unavailable | same |
| SDA AppDomain hosting | secondary AppDomains removed | `SharpDevelopHost.CreateDomain` throws; in-process hosting still works |
| EDMX code generation | `System.Data.Entity.Design` (`EntityCodeGenerator`) is Framework-only; EF Core has no EDMX model | `EntityModelCodeGenerator.GenerateCode` throws; type kept because the manifest registers it by name |
| SQL Server network discovery | `SqlDataSourceEnumerator` not carried forward by any modern driver | `SQLServerDatabaseDriver.PopulateDatasources` returns an empty list, so the user types the server name |
| FxCop rule listing | rule assemblies were loaded into a throw-away AppDomain; secondary AppDomains are gone, and FxCop's rule DLLs are .NET Framework binaries | `FxCopWrapper.GetRuleListAndSort` throws; `RunGetRuleList` already degrades to an empty rule list |
| T4 template isolation | same AppDomain removal | `TextTemplatingAppDomain` returns null, the T4 host contract for "run in the current domain". Templates still transform; their assemblies can no longer be unloaded |
| IIS6 virtual directory | `System.EnterpriseServices.Internal.IISVirtualRoot` (COM+ metabase) removed | `IIS6Administrator.CreateVirtualDirectory` throws; IIS7+ path is unaffected |
| mcs assembly emission | `AssemblyBuilder.Save` etc. removed | `Parser/mcs/ReflectionEmitCompat.cs` — shims throw; NRefactory only *parses* |

Smaller fixes: `Marshal.GetTypeLibName` → `ITypeLib.GetDocumentation(-1, …)`;
`Debug.Listeners` → `Trace.Listeners`; `AppDomainSetup.ConfigurationFile` → `AppContext.BaseDirectory`;
`MethodInvoker` disambiguated (.NET 8 added `System.Reflection.MethodInvoker`);
the .NET 4.5 registry probe in `CheckEnvironment` replaced with an `Environment.Version` check.

## Remaining work

1. **Add-in projects (21 remaining).** Convert bottom-up. Note the pattern found with
   `CSharpBinding`: an add-in whose `<Manifest>` declares `<Dependency addin="X"/>` is
   silently disabled at startup unless X is also present, so convert dependency-first.
   Prioritise the UI add-ins under `src/AddIns/DisplayBindings/` (XmlEditor, HexEditor,
   ResourceEditor, SettingsEditor, IconEditor, ClassDiagram, ILSpyAddIn, WpfDesign).
2. **Scope decisions in force:** Debugger and Profiler are OUT of scope. Note `ILSpyAddIn`
   cannot be converted while the debugger is out of scope - it has a hard
   `ProjectReference` to `Debugger.Core`, so it is blocked, not merely unstarted.

3. **Subsystems needing rewrites, not retargeting:**
   - **Debugger.Core** — ICorDebug COM interop against the .NET Framework CLR.
     Debugging .NET 10 needs a different debugger stack.
   - **Profiler** — C++/CLI project plus a native profiler, needing an ARM64 toolchain.
   - **MSBuild integration** — `Microsoft.Build.Engine` (the 3.5 API) is gone; the
     `BuildWorker35/120/140` projects assume side-by-side Framework MSBuilds.
4. **Binary dependencies (~40 DLLs)** compiled for .NET Framework, several native or
   x86-only with no ARM64 build: SharpSvn, SQLite, `Noesis.Javascript` (C++/CLI),
   Irony, IQToolkit, NuGet.Core, iTextSharp.
5. **Submodules** (`AvalonEdit`, `NRefactory`, `WpfDesigner`, `cecil`) are separate repos;
   changes there need upstreaming or vendoring.
6. **Cosmetic:** the About/error banner still reports `.NET Version : 4.8.09221` from the
   old `DotnetDetection` registry probe.

`DotnetDetection` itself was intentionally left alone — it reports which .NET Framework
versions are installed, which the project system uses to decide the target frameworks a
user may build against. Only the self-hosting check in `SharpDevelopMain` was changed.
