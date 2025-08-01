using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ShapeShiftManager;

public static class Helpers
{
    private static readonly List<Type> IgnoredProperties = new List<Type>()
    {
        typeof(Transform), 
        typeof(Transform[])
    };
    public static T? Convert<TSource, T>(this GameObject obj) where TSource : MonoBehaviour where T : MonoBehaviour
    {
        // Get the existing component
        TSource oldComponent = obj.GetComponent<TSource>();
        if (oldComponent == null)
        {
            // Debug.LogWarning($"No component of type {typeof(TSource).Name} found on {obj.name}.");
            return null;
        }

        // Add the new component
        T newComponent = obj.AddComponent<T>();
        if (newComponent == null)
        {
            // Debug.LogError($"Failed to add {typeof(T).Name} to {obj.name}.");
            return null;
        }

        // Copy fields
        FieldInfo[] oldFields = typeof(TSource).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo[] newFields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        foreach (var oldField in oldFields)
        {
            if (!oldField.IsPublic && oldField.GetCustomAttribute<SerializeField>() == null) continue;

            // Find matching field in new type
            FieldInfo? matchingField = newFields.FirstOrDefault(f => f.Name == oldField.Name && f.FieldType == oldField.FieldType);
            if (matchingField != null)
            {
                matchingField.SetValue(newComponent, oldField.GetValue(oldComponent));
            }
        }

        // Remove old component
        Object.Destroy(oldComponent);
        return newComponent;
    }
    
    public static T? Copy<T>(this GameObject target, GameObject source) where T : MonoBehaviour
    {
        T? sourceComponent = source.GetComponent<T>();
        if (sourceComponent == null)
        {
            Debug.LogError($"No component of type {typeof(T).Name} found on the source GameObject.");
            return null;
        }

        T? targetComponent = target.GetComponent<T>();
        if (targetComponent == null)
        {
            // Debug.LogWarning($"Target GameObject does not have {typeof(T).Name}.");
            targetComponent = target.AddComponent<T>();
            // Debug.LogWarning($"Adding {typeof(T).Name} component");
        }

        FieldInfo[] fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        foreach (var field in fields)
        {
            if (!field.IsPublic && field.GetCustomAttribute<SerializeField>() == null) continue;
            FieldInfo? targetField = typeof(T).GetField(field.Name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (targetField != null && targetField.FieldType == field.FieldType)
            {
                if (IgnoredProperties.Contains(targetField.FieldType)) continue;
                field.SetValue(targetComponent, field.GetValue(sourceComponent));
            }
        }

        return targetComponent;
    }

    public static void Remove<T>(this GameObject prefab) where T : Component
    {
        if (prefab.TryGetComponent(out T component)) Object.Destroy(component);
    }

    public static string PluralizeGroup(string group)
    {
        switch (group.ToLower())
        {
            case "wolf": return "$label_wolves";
            case "boar": return "$label_boars";
            case "lox": return "$label_loxen";
            case "chicken": return "$label_chickens";
            case "asksvin": return "$label_asksvins";
            default: return FormatPascal(group);
        }
    }
    public static string FormatPascal(string input)
    {
        if (input.IsNullOrWhiteSpace()) return input;
        string withSpaces = Regex.Replace(input, "(?<!^)([A-Z])", " $1");
        
        string[] words = withSpaces.Split(' ');
        for (int i = 1; i < words.Length; i++)
        {
            words[i] = words[i].ToLower();
        }

        return string.Join(" ", words);
    }
}