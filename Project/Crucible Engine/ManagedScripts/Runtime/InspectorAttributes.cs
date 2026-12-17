/*************************************************************************
* \file:         InspectorAttributes.cs
* \brief         Attributes that shape how the Inspector (and the Data Asset
*                window) shows a script's public fields: headers, on/off
*                sections, fields shown only for some choices, sliders,
*                steppers, one-row list items and pick-by-name dropdowns.
*                Part of Crucible.ScriptCore.dll.
*
* \details
*    They only change the editor's layout; saved values and the game are
*    the same with or without them.
*
*        [SectionTabs]                       // the class: a row of buttons, one per Section
*        public class Settings : ScriptableObject
*        {
*            [Header("Look")] public Model Model;
*            [Tooltip("Radius in metres")] [Min(0)] public float Size = 0.2f;
*            [Stepper(1, 5)] public int Count = 1;        // -5 -1 [ 1 ] +1 +5
*            [Range(0, 360)] public float Angle;          // a slider
*
*            [Section("Extra")] public bool UseExtra;    // a bool: the section's on/off box
*            public float Strength = 90f;                 // shown only while UseExtra is on
*
*            [Section("Steps")] [Inline] public Step[] Steps;   // each item on one row
*            public Part[] Parts;
*        }
*
*        [Serializable] public class Step
*        {
*            public StepKind Kind;
*            [ShowIf("Kind", StepKind.Wait)] public float Seconds;   // only for Wait
*            [PickFrom("Parts")] public string Part = "";            // a dropdown of Parts[i].Name
*        }
*
*    Sections run from their field to the next [Section] or [EndSection].
*    ShowIf / HideIf / PickFrom name a field of the same object (ShowIf,
*    HideIf) or of the object being edited (PickFrom: the script or asset).
*
*    C++ side: ScriptRuntime::GetClassUi (Engine/src/Scripting) reads them
*    into ScriptClassUi; the widgets are in Editor/src/ImGui.
**************************************************************************/
using System;

namespace Crucible
{
    /// <summary>A bold title line above this field.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class HeaderAttribute : Attribute
    {
        public readonly string Text;
        public HeaderAttribute(string text) { Text = text ?? ""; }
    }

    /// <summary>Shown when the mouse is over the field.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class TooltipAttribute : Attribute
    {
        public readonly string Text;
        public TooltipAttribute(string text) { Text = text ?? ""; }
    }

    /// <summary>
    /// Starts a section titled `title` at this field. On a bool field, the bool is the section's
    /// on/off box and the section's other fields only show while it is on.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class SectionAttribute : Attribute
    {
        public readonly string Title;
        public SectionAttribute(string title) { Title = title ?? ""; }
    }

    /// <summary>Ends the current section: this field and the ones after it are outside any section.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class EndSectionAttribute : Attribute
    {
    }

    /// <summary>
    /// On a class: its sections become a row of buttons (green while a section's on/off box is on)
    /// and one section is shown at a time. Fields before the first section are always shown.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = true)]
    public sealed class SectionTabsAttribute : Attribute
    {
    }

    /// <summary>
    /// Shows this field only when the field `field` of the same object has one of `values` (enum
    /// values, numbers or bools). With no values: when that field is true / not zero / not empty.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class ShowIfAttribute : Attribute
    {
        public readonly string Field;
        public readonly int[] Values;
        public ShowIfAttribute(string field, params object[] values) { Field = field ?? ""; Values = Numbers(values); }

        internal static int[] Numbers(object[] values)
        {
            if (values == null) return new int[0];
            var numbers = new int[values.Length];
            for (int i = 0; i < values.Length; i++)
                numbers[i] = values[i] is bool ? ((bool)values[i] ? 1 : 0) : Convert.ToInt32(values[i]);
            return numbers;
        }
    }

    /// <summary>The opposite of ShowIf: hides this field when `field` has one of `values` (or is true).</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class HideIfAttribute : Attribute
    {
        public readonly string Field;
        public readonly int[] Values;
        public HideIfAttribute(string field, params object[] values) { Field = field ?? ""; Values = ShowIfAttribute.Numbers(values); }
    }

    /// <summary>A slider from min to max for a float or int field (Ctrl+click to type a value).</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class RangeAttribute : Attribute
    {
        public readonly float Min, Max;
        public RangeAttribute(float min, float max) { Min = min; Max = max; }
    }

    /// <summary>The Inspector won't let a float or int field go below this.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class MinAttribute : Attribute
    {
        public readonly float Value;
        public MinAttribute(float value) { Value = value; }
    }

    /// <summary>An int field with -big -small [value] +small +big buttons.</summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class StepperAttribute : Attribute
    {
        public readonly int Small, Big;
        public StepperAttribute(int small = 1, int big = 5) { Small = small; Big = big; }
    }

    /// <summary>
    /// On a list of [Serializable] items (or on the item class): each item is drawn on one row,
    /// its fields side by side without labels (hover one for its name).
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = true)]
    public sealed class InlineAttribute : Attribute
    {
    }

    /// <summary>
    /// On a [Serializable] class field: its fields are drawn right here, at this object's level,
    /// instead of inside a fold-out (with the class's own sections and [SectionTabs]).
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class FlattenAttribute : Attribute
    {
    }

    /// <summary>
    /// A string field picked from a dropdown: the `nameField` of each item of the list `list`, a
    /// field of the script or data asset being edited ("Children" -> Children[i].Name).
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class PickFromAttribute : Attribute
    {
        public readonly string List, NameField;
        public PickFromAttribute(string list, string nameField = "Name") { List = list ?? ""; NameField = nameField ?? "Name"; }
    }
}
