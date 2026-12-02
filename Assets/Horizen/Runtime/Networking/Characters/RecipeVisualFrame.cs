using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Horizen.Networking.Characters
{
    /// <summary>Bounded observer-only presentation descriptions. No native gameplay or private item state.</summary>
    [Serializable]
    internal sealed class RecipeVisualFrame
    {
        internal const int MaximumBytes = 4090;
        public int schema = 1;
        public Part body;
        public Gear[] equipment = Array.Empty<Gear>();
        public Vector3 scale = Vector3.one;

        [Serializable]
        internal sealed class Part
        {
            public string address, controller, mount;
            public int slot = -1;
            public bool rootMount;
            public Vector3 position, scale = Vector3.one;
            public Quaternion rotation;

        }

        [Serializable]
        internal sealed class Gear
        {
            public Part visual;
            public Part[] attachments = Array.Empty<Part>();
        }

        internal static RecipeVisualFrame Parse(string json)
        {
            if (string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new ArgumentException("Invalid visual frame size.");
            var frame = JsonUtility.FromJson<RecipeVisualFrame>(json);
            if (frame == null || frame.schema != 1 || frame.body == null || frame.equipment == null || frame.equipment.Length > 16 || !Scale(frame.scale)) throw new ArgumentException("Invalid visual frame.");
            ValidatePart(frame.body, false);
            if (frame.body.slot != -1 || frame.body.rootMount || frame.body.mount != ".") throw new ArgumentException("Invalid body description.");
            var slots = new HashSet<int>();
            var total = 1;
            foreach (var gear in frame.equipment)
            {
                if (gear == null || gear.attachments == null || gear.attachments.Length > 16) throw new ArgumentException("Invalid equipment attachments.");
                var part = gear.visual;
                ValidatePart(part, false);
                if (part.slot < 0 || part.slot > 127 || !slots.Add(part.slot)) throw new ArgumentException("Invalid visual equipment slot.");
                total += 1 + gear.attachments.Length;
                foreach (var attachment in gear.attachments) ValidatePart(attachment, true);
            }
            if (total > 64) throw new ArgumentException("Visual part capacity exceeded.");
            return frame;
        }

        private static void ValidatePart(Part part, bool attachment)
        {
            if (part == null || !Address(part.address) || !string.IsNullOrEmpty(part.controller) && !Address(part.controller) || !Path(part.mount) || !Finite(part.position) || part.position.sqrMagnitude > 1000000 || !Scale(part.scale) || !Finite(part.rotation) || part.rootMount && part.mount != "." || attachment && (!string.IsNullOrEmpty(part.controller) || part.slot != -1 || part.rootMount))
                throw new ArgumentException("Invalid visual part.");
        }

        private static bool Address(string address) => !string.IsNullOrWhiteSpace(address) && address.Length <= 256 && !address.Any(char.IsControl);
        private static bool Path(string path) => path == "." || !string.IsNullOrEmpty(path) && path.Length <= 512 && path.Split('/').All(segment => segment.Length > 0 && segment != "." && segment != ".." && !segment.Any(char.IsControl));
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static bool Scale(Vector3 value) => Finite(value) && value.x > 0 && value.y > 0 && value.z > 0 && value.sqrMagnitude <= 30000;
        private static bool Finite(Quaternion value) => Finite(value.x) && Finite(value.y) && Finite(value.z) && Finite(value.w) && Mathf.Abs(Quaternion.Dot(value, value) - 1) < 0.01f;

        internal static string Encode(RecipeVisualFrame frame)
        {
            var json = JsonUtility.ToJson(frame);
            Parse(json);
            return json;
        }

        /// <summary>Reject ambiguous name paths instead of mounting an item on the wrong bone.</summary>
        internal static string RelativePath(Transform root, Transform leaf)
        {
            var names = new Stack<string>();
            while (leaf != root)
            {
                if (leaf == null || leaf.parent == null || leaf.name.Contains("/") || leaf.name == "." || leaf.name == "..") throw new InvalidOperationException("Visual mount is outside the active model.");
                var matches = 0;
                foreach (Transform sibling in leaf.parent) if (sibling.name == leaf.name) matches++;
                if (matches != 1) throw new InvalidOperationException("Ambiguous visual mount.");
                names.Push(leaf.name); leaf = leaf.parent;
            }
            return names.Count == 0 ? "." : string.Join("/", names);
        }

        internal static Transform FindMount(Transform root, string path)
        {
            if (path == ".") return root;
            foreach (var name in path.Split('/'))
            {
                Transform found = null;
                foreach (Transform child in root)
                {
                    if (child.name != name) continue;
                    if (found != null) throw new InvalidOperationException("Ambiguous visual mount.");
                    found = child;
                }
                root = found ?? throw new InvalidOperationException("Missing visual mount: " + path);
            }
            return root;
        }

        internal static Part FromTransform(string address, string controller, string mount, Transform transform, int slot = -1) => new Part
        {
            address = address, controller = controller ?? "", mount = mount, slot = slot,
            position = transform.localPosition, rotation = transform.localRotation.normalized, scale = transform.localScale
        };
    }
}
