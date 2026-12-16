# SceneFlow

Data-driven additive scene loading with VContainer scoping and one-click Editor launch.

You describe **what each scene needs** (`SceneDefinition`) and **what a run consists of** (`RunProfile`).
A `SceneFlowBootstrap` in your boot scene turns the chosen profile into a load plan, registers the
profile's services, and loads every scene additively through Addressables in dependency order.

Assemblies: `GameLib.SceneFlow` (runtime, no `UnityEditor`), `GameLib.SceneFlow.Editor` (toolbar,
launcher, validator), `GameLib.SceneFlow.Tests` (EditMode). The runtime asmdef is
`autoReferenced: false` - reference `GameLib.SceneFlow` explicitly from your game asmdef.

---

## Assets at a glance

| Asset | Fields | Purpose |
|---|---|---|
| `SceneDefinition` | `Scene` (Addressable `AssetReference` to a `.unity`), `RequiredScenes` | One per scene. "This scene can't exist without those scenes also loaded." Identity = the scene asset's GUID. |
| `RunProfile` | `Scenes`, `ActiveScene`, `Installers`, `ParentOverrides` | One launch scenario: which scenes to request, which becomes Unity's active scene, which services exist. |
| `SceneFlowInstaller` | (your subclass) | `ScriptableObject` + VContainer `IInstaller`. Registers services into the **host** scope before anything loads. |
| `SceneFlowSettings` | `DefaultProfile`, `DebugProfile`, `DefaultIsolationInstallers`, Bootstrap scene, DevelopmentHost scene | Exactly **one** per project. More than one = every launch fails with an error listing them. |

Create them via **Create → GameLib → SceneFlow → …**.

### RunProfile fields

- **`Scenes`** - scenes to request. Their `RequiredScenes` are added automatically (transitively);
  don't list them again. Requesting the same scene twice is an error.
- **`ActiveScene`** - becomes `SceneManager.GetActiveScene()` after the plan loads, i.e. where
  `Instantiate`d objects land. Must be part of the resolved plan. Empty = the last entry in `Scenes`.
- **`Installers`** - run in list order inside the host `LifetimeScope.Configure`.
- **`ParentOverrides`** - `Child`/`Parent` pairs: Child's scene scope parents to Parent's scene scope
  instead of the host. Both must already be in the plan; an override never adds scenes.

---

## Example

```
Scenes (SceneDefinitions)            Profiles
  System      Required: -              Release   Scenes: [CompanyLogo]           Active: CompanyLogo
  CompanyLogo Required: System         Debug     Scenes: [DebugOverlay, CompanyLogo] Active: CompanyLogo
  Game        Required: System         QuickRun  Scenes: [DebugOverlay, Game]    Active: Game
  DebugOverlay Required: System        (all)     Installers: [GameCoreInstaller]
```

Launching `Debug` loads **System → DebugOverlay → CompanyLogo**, sets CompanyLogo active, and every
scene's `LifetimeScope` (if it has one) is a child of the bootstrap scope, so it can resolve whatever
`GameCoreInstaller` registered.

A profile only describes the **initial** set of scenes. Later transitions (logo → menu → game) are
game code calling `SceneOrchestrator` (see [Runtime API](#runtime-api)); scenes you never unload -
like a debug overlay - stay loaded for the whole session.

---

## Setup (once per project)

1. Create a **Boot** scene and a **DevelopmentHost** scene, each with one `SceneFlowBootstrap`
   component (it's a `LifetimeScope`) referencing the settings asset. Put Boot first in Build
   Settings. Neither needs to be Addressable.
2. Create the `SceneFlowSettings` asset: assign both scenes, a `DefaultProfile`, and optionally
   `DefaultIsolationInstallers`.
3. Make your content scenes Addressable, create a `SceneDefinition` per scene, and at least one
   `RunProfile`.
4. Run **GameLib → SceneFlow → Validate SceneFlow**.

### Adding a scene

1. Mark the `.unity` Addressable.
2. Create a `SceneDefinition`, assign `Scene`, add `RequiredScenes`.
3. Add it to a profile's `Scenes` (or load it at runtime via `SceneOrchestrator`).
4. Optional: give the scene **one** root `LifetimeScope` for its own registrations.

### Writing an installer

```csharp
[CreateAssetMenu(menuName = "Game/Installers/Game Core Installer")]
public sealed class GameCoreInstaller : SceneFlowInstaller
{
    public override void Install(IContainerBuilder builder)
    {
        builder.Register<SceneTransitionService>(Lifetime.Singleton);
    }
}
```

Keep the class in a **block-scoped namespace** if `.asset` files reference it and you hit
serialization resolution issues. Swap real services for fakes by giving a profile (or the isolation
picker) a different installer list - no scene changes needed.

---

## Launching

| How | Host scene | Profile / installers used |
|---|---|---|
| Toolbar **▶ Profile** | Boot | Profile selected in the toolbar dropdown |
| Toolbar **▶ Isolated** | DevelopmentHost | Only the selected/open scene (+ its required scenes); installers from the toolbar's Isolation dropdown, or `DefaultIsolationInstallers` if empty |
| Ctrl+P with Boot open | Boot | `SceneFlowSettings.DefaultProfile` |
| Ctrl+P with any other scene open | - | **SceneFlow is not involved** - Unity plays that scene as-is |
| Player build | Boot | `DefaultProfile`, or `DebugProfile` with a debug define (see below). Isolated runs are Editor-only |

The startup profile is `DebugProfile` when the `CONSOLE` define is set, or when `DEBUG` is set outside
the Editor (Unity sets it in development builds). Otherwise, or when `DebugProfile` is unassigned, it is
`DefaultProfile`. `CONSOLE` also applies to Ctrl+P with Boot open.

The toolbar (`GameLib/SceneFlow`, left side) saves modified scenes, sets
`EditorSceneManager.playModeStartScene` for that one Play session, and passes the request through
`SessionState`. Both are cleared on entering Play and on returning to Edit Mode, so ordinary Play is
never hijacked. Selections are stored by asset GUID, so renaming profiles is safe.

**▶ Isolated** requires the scene to have exactly one `SceneDefinition`. An installer selected in
the Isolation dropdown that can't be resolved aborts the launch instead of running with fewer services.

---

## What happens at runtime

1. `SceneFlowBootstrap.Awake` reads the Editor launch request (or `DefaultProfile`) and builds a
   `ScenePlan` via `SceneOrchestrator.TryBuildPlan`. Validation errors are logged and **nothing loads**.
2. `Configure` registers `SceneFlowSettings`, `SceneOrchestrator`, then runs the profile's installers.
3. After the container builds, the `SceneFlowStartup` entry point calls `ExecutePlanAsync`.
4. For each scene in load order: Addressables `LoadSceneAsync` (additive) inside
   `LifetimeScope.EnqueueParent(parent)`, so the scene's root scope is parented before it's built;
   then every `ISceneFlowInitializer` in the scene is awaited (hierarchy order) before the next scene.
5. `ActiveScene` is set.

### Load order

A depth-first walk over the requested scenes **in `Scenes` order**, emitting each scene after its
`RequiredScenes` and its DI parent. So dependencies and DI parents always load first; otherwise
`Scenes` order is preserved. Cycles - through `RequiredScenes`, `ParentOverrides`, or a mix - fail
with the full chain, e.g. `A --[requires]--> B --[has DI parent]--> A`.

### DI scoping rules

- No override → the scene's scope parents to the **host** (the `SceneFlowBootstrap`).
- Explicit override → the parent scene must be loaded **and** have its own scope. No silent fallback
  to the host; a content-only scene can't be a DI parent.
- A scene may have **zero or one** independent root `LifetimeScope` (nested child scopes are fine).
  Two root scopes = load fails and the scene is unloaded.
- A scope can't be re-parented: requesting an already-loaded scene again with a *different* parent
  fails. Same parent = no-op (loads are idempotent).

### Readiness

Implement `ISceneFlowInitializer.WaitUntilReadyAsync(ct)` on any component in a scene when dependent
scenes must not load until it's done (e.g. data loaded, async setup). VContainer's `IAsyncStartable`
is **not** awaited by SceneFlow - bridge it through this hook if order matters. A throw or cancel
counts as a failed load.

### Failure and rollback

Any failure (Addressables error, bad scope setup, initializer throws, `SetActiveScene` rejected)
unloads everything **this** call newly loaded, in reverse order; scenes loaded before the call are
untouched. Every failure is logged and published on `OnLoadFailed`. Cancellation is honored between
scenes; an Addressables load already in flight is allowed to finish and is then unloaded.

---

## Runtime API

Inject `SceneOrchestrator` (registered by the bootstrap as a singleton in the host scope).

```csharp
// Load more scenes on top of what's loaded.
if (!SceneOrchestrator.TryBuildPlan(new[] { nextScene }, null, nextScene,
        out var plan, out var defsByGuid, out var errors))
{
    Debug.LogError(string.Join("\n", errors));
    return;
}
SceneFlowResult load = await _orchestrator.ExecutePlanAsync(plan, defsByGuid, progress: null, ct);

// Unload by scene asset GUID. Refused while another loaded scene requires it or uses it as DI parent.
SceneFlowResult unload = await _orchestrator.UnloadSceneAsync(currentScene.Scene.AssetGUID, ct);
```

- `SceneFlowResult`: `Success`, `WasCancelled`, `Context`, `ErrorMessage`, `Error` (original exception).
- Observables (R3): `OnLoadStarted`, `OnLoadProgress`, `OnLoadCompleted`, `OnLoadFailed`. `IsBusy`
  while an operation holds the internal lock (calls are serialized, not rejected).
- Already-loaded required scenes (e.g. `System`) are reused, not reloaded.

A "replace" transition is just load-next then unload-current; wrap it in a small game-side service.

---

## Validation and tests

**GameLib → SceneFlow → Validate SceneFlow** checks every definition and profile (missing scene
references, duplicate scene GUIDs, settings sanity) and runs each profile through the **same**
`TryBuildPlan` used at runtime, so cycles and bad overrides are caught before Play. It does not open
scenes, so "more than one root `LifetimeScope`" is only caught at runtime.

EditMode tests (`GameLib.SceneFlow.Tests`) cover plan building and validation: ordering, cycles
across both edge types, duplicate/invalid overrides. Actual Addressables loading, scope parenting,
rollback, and the toolbar handoff are not covered by automated tests.

---

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| Play shows only the Boot scene, Console: "No launch request and no DefaultProfile" | `SceneFlowSettings.DefaultProfile` unassigned. |
| "Run Profile 'X' failed validation" | Run Validate SceneFlow; the message names the scene/edge. |
| "Requested scene … has no known SceneDefinition" / Isolated: "No SceneDefinition references scene" | Scene not wrapped in a `SceneDefinition`, or two definitions point at it. |
| Addressables "invalid key" on load | The `.unity` isn't in an Addressables group. |
| Scene's services don't resolve | Missing registration in the profile's installers (host) - check which profile actually ran. |
| Objects spawn in the wrong scene | `ActiveScene` points at the wrong scene (e.g. a debug overlay). |
| Ordinary Play ignores SceneFlow | Expected unless Boot is the open scene; use the toolbar. |
| Every launch fails mentioning multiple settings | Delete the extra `SceneFlowSettings` asset. |
