# Inspector attributes and curves

Attributes on a script's or data asset's public fields change how the Inspector and the Data
Asset window lay them out. They change only the editor: saved values and the game are the same
with or without them. They live in `ManagedScripts/Runtime/InspectorAttributes.cs`
(namespace `Crucible`).

| Attribute | On | What it does |
|---|---|---|
| `[Header("Look")]` | field | A title line above the field. |
| `[Tooltip("...")]` | field | Text shown when the mouse is over the field. |
| `[Section("Homing")]` | field | Starts a section, which runs to the next `[Section]` or `[EndSection]`. On a `bool`, the bool becomes the section's on/off box, and the section's other fields only show while it is on. |
| `[EndSection]` | field | This field and the ones after it are outside any section. |
| `[SectionTabs]` | class | The class's sections become a row of buttons (green while a section's box is on). One section is shown at a time. Fields before the first section always show. |
| `[ShowIf("Kind", Kind.A, Kind.B)]` | field | Shows the field only while `Kind`, another field of the same object, has one of these values. Enums, ints and bools all work. With no values it means "while that field is true / not 0 / not empty". |
| `[HideIf(...)]` | field | The opposite of `ShowIf`. |
| `[Range(0, 360)]` | float, int | A slider. Ctrl+click it to type a value. |
| `[Min(0)]` | float, int | The Inspector won't go below this. |
| `[Stepper(1, 5)]` | int | `-5 -1 [ n ] +1 +5` buttons. |
| `[Inline]` | list field, or a `[Serializable]` class | Each list item is drawn on one row, its fields side by side without labels (hover one for its name). Lists and groups inside an item open from a "..." button. |
| `[Flatten]` | `[Serializable]` class field | Its fields are drawn at this level instead of inside a fold-out, with the class's own sections and tabs. |
| `[PickFrom("Parts")]` | string | A dropdown of the `Name` of each item of the list field `Parts` of the object being edited. `[PickFrom("Parts", "Title")]` uses another field. A name no item has any more shows in red. |

```csharp
[SectionTabs]
public class Settings : ScriptableObject
{
    [Header("Look")] public Model Model;
    [Tooltip("Radius in metres")] [Min(0)] public float Size = 0.2f;
    [Stepper(1, 5)] public int Count = 1;
    [Range(0, 360)] public float Angle;

    [Section("Extra")] public bool UseExtra;     // the section's on/off box
    public Curve Strength = Curve.Constant(1f);  // shown only while UseExtra is on

    [Section("Steps")] [Inline] public Step[] Steps;
    public Part[] Parts;
}

[Serializable] public class Step
{
    public StepKind Kind;
    [ShowIf("Kind", StepKind.Wait)] public float Seconds;
    [PickFrom("Parts")] public string Part = "";
}
```

## Fields of an abstract class (a type dropdown)

A field (or list) whose type is an abstract `[Serializable]` class holds any of its
`[Serializable]` subclasses, Unity's `[SerializeReference]` with a type picker.

- **In the Inspector:** it shows a dropdown: None, or one of the subclasses. Picking one shows
  that class's own fields under it.
- **Adding a subclass:** add one in C# and it appears in the dropdown automatically. There is
  nothing to register.

```csharp
[Serializable] public abstract class Effect { public abstract void Apply(Entity target); }
[Serializable] public sealed class Heal : Effect { public float Amount = 10f; public override void Apply(Entity t) { ... } }
[Serializable] public sealed class Burn : Effect { public float Seconds = 3f; public override void Apply(Entity t) { ... } }

public Effect OnPickup;       // dropdown: None / Heal / Burn
public Effect[] OnHit;        // a list, each item its own type
```

The value saves the subclass's name (in `ScriptFieldValue::text`) with its fields. A class that
was renamed or deleted loads as None, with a warning in the console.

Fields nest up to 12 levels (`MaxFieldDepth` in `ScriptRuntime.cpp`; each list item and each group is
one level). It was 6. Data such as "a list of groups whose items hold polymorphic groups with lists
of their own" needs about 9. For example, a boss phase's move whose attack is a combo of steps.
Anything deeper than 12 is not saved.

Engine side:
- `SerializableClassOf` accepts abstract classes.
- Reading and writing fields use the object's own class.
- `ScriptRuntime::GetClassUi` reports `isAbstract` and the subclasses.
- The Editor's `ScriptFieldWidgets::SubclassPicker` draws the dropdown.

## Curve

`Crucible.Curve` (`ManagedScripts/Runtime/Curve.cs`) is a value that changes over time.

- **In the Inspector:** a field of this type shows a small graph. Click it to open the editor:
  - drag a point to move it;
  - double-click to add a point;
  - right-click a point to remove it;
  - or pick a preset: Flat, Rise, Fall, Ease In / Out / In-Out, Sine, Cosine, Bump, Pause, Late Step, Reverse.
    (As a turn rate, Cosine weaves evenly left and right; Sine drifts to one side.)

  Under the graph are its settings:
  - **Wrap:** past the end it holds the last value (Clamp), starts again (Loop) or goes back and forth (PingPong).
  - **Period:** how many seconds the graph covers.
  - **Period Is Lifetime:** the period is the lifetime passed to `Evaluate`.
- **The points:** each point is (time 0..1, value). The line between points is straight, or a
  smooth curve when `Smooth` is ticked.

```csharp
public Curve Speed = Curve.Linear(1f, 0f);    // also Constant, EaseInOut, Sine, Cosine, Make(smooth, points...)
float k = Speed.Evaluate(age, lifetime);      // seconds; lifetime is used with Period Is Lifetime
```

The Editor draws the graph with its own copy of the same maths (`Editor/src/ImGui/CurveWidget.cpp`).
Keep the two in step.

## Where the code is

- **C++ side:** `ScriptRuntime::GetClassUi` reads the attributes into `ScriptClassUi` / `ScriptFieldUi`
  (`Engine/src/Scripting/ScriptTypes.h`).
- **Editor side:** `ScriptFieldWidgets::DrawFields` lays out an object's fields, and `DrawValue` draws
  one field (`Editor/src/ImGui/ScriptFieldLayout.cpp`, `ImGuiPanel_Inspector.cpp`, `CurveWidget.cpp`).
