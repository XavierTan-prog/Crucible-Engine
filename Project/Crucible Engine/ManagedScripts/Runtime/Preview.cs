/*************************************************************************
* \file:         Preview.cs
* \brief         Drawing into an Editor preview: a data asset class with a
*                public DrawPreview method gets a live 3D view beside its
*                fields in the Data Asset window. Part of Crucible.ScriptCore.
*
* \details
*        public sealed class ShotData : ScriptableObject
*        {
*            public int Count = 5;
*            ...
*            // Called every Editor frame while the asset is open; the object
*            // holds the window's current (unsaved) values. Keep its state in
*            // fields: the same object is called again next frame.
*            public void DrawPreview(float deltaTime)
*            {
*                Preview.Focus(Vector3.Zero, 15f);
*                Preview.Sphere(new Vector3(0f, 1f, 0f), 0.5f, Color.White);
*                Preview.Line(Vector3.Zero, new Vector3(0f, 0f, 10f), Color.Red);
*            }
*        }
*
*    Positions are in the preview's own space (the Editor draws it far from
*    the scene). Calls outside a preview do nothing visible.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    public static class Preview
    {
        /// <summary>Draws a model asset at position, turned yawDegrees about up, scaled.</summary>
        public static void Model(Model model, Vector3 position, float yawDegrees = 0f, float scale = 1f)
        {
            if (model == null) return;
            ModelInternal(model.IdLow, model.IdHigh, ref position, yawDegrees, scale);
        }

        /// <summary>Draws a sphere.</summary>
        public static void Sphere(Vector3 centre, float radius, Color colour)
        {
            SphereInternal(ref centre, radius, ref colour);
        }

        /// <summary>Draws a line (thin, not lit).</summary>
        public static void Line(Vector3 from, Vector3 to, Color colour)
        {
            LineInternal(ref from, ref to, ref colour);
        }

        /// <summary>Points the preview camera at centre, far enough back to show radius metres round it.</summary>
        public static void Focus(Vector3 centre, float radius)
        {
            FocusInternal(ref centre, radius);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void ModelInternal(int idLow, int idHigh, ref Vector3 position, float yaw, float scale);
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void SphereInternal(ref Vector3 centre, float radius, ref Color colour);
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void LineInternal(ref Vector3 from, ref Vector3 to, ref Color colour);
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void FocusInternal(ref Vector3 centre, float radius);
    }
}
