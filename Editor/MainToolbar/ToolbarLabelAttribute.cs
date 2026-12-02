using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace GameLib.Editor
{
    [AttributeUsage(AttributeTargets.Method)]
    public class ToolbarLabelAttribute : Attribute
    {
        private static MethodInfo[] _methods;

        public static MethodInfo[] Methods => _methods ??= TypeCache.GetMethodsWithAttribute<ToolbarLabelAttribute>()
            .Where(m => m.IsStatic && m.ReturnType == typeof(string) && m.GetParameters().Length == 0)
            .ToArray();

        public static string GetName(MethodInfo method) => $"{method.DeclaringType.Name}.{method.Name}";

        public static string Invoke(string name)
        {
            var method = Methods.FirstOrDefault(m => GetName(m) == name);
            return method?.Invoke(null, null) as string;
        }
    }

    public class ToolbarLabelSelectorAttribute : PropertyAttribute
    {
    }

    [CustomPropertyDrawer(typeof(ToolbarLabelSelectorAttribute))]
    public class ToolbarLabelSelectorDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var options = ToolbarLabelAttribute.Methods.Select(ToolbarLabelAttribute.GetName).Prepend("None").ToArray();
            var index = Mathf.Max(0, Array.IndexOf(options, property.stringValue));
            index = EditorGUI.Popup(position, label.text, index, options);
            property.stringValue = index == 0 ? string.Empty : options[index];
        }
    }
}
