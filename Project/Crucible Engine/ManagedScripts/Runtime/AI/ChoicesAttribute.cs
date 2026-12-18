using System;

namespace Crucible.AI
{
    /// <summary>
    /// A node's or condition's string field picked from a list instead of typed: the graph editor
    /// shows a dropdown of what a static method on the node's class returns.
    /// </summary>
    /// <remarks>
    /// The method takes the asset id of the graph file the node is in (0 = not saved yet) and
    /// returns the values to offer, so the list can depend on who uses that graph:
    /// <code>
    /// [Choices(nameof(MoveNames))] public string Move = "";
    /// public static string[] MoveNames(ulong graphId) { ... every move of the enemies running graphId ... }
    /// </code>
    /// The value saved is the text picked. A value the list no longer offers is kept (shown in red)
    /// until someone picks again. An empty list (or a method that throws) leaves a plain text box.
    /// The engine only calls the method while the dropdown is open in the editor.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
    public sealed class ChoicesAttribute : Attribute
    {
        /// <summary>The static method's name, on the node's class (or a base class).</summary>
        public string Method { get; private set; }

        public ChoicesAttribute(string method) { Method = method ?? ""; }
    }
}
