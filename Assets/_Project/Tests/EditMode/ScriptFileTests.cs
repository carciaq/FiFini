using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fifini.Tests
{
    /// <summary>
    /// Unity needs every MonoBehaviour / ScriptableObject class in a file of the same name: that file's MonoScript is
    /// what scenes and builds reference. A class without one (e.g. a second component declared in another class's
    /// file) still works in the editor, but AddComponent embeds a placeholder MonoScript in the scene and the player
    /// misreads the component's data: "level0 is corrupted! [Position out of bounds!]" at startup.
    /// </summary>
    public class ScriptFileTests
    {
        [Test]
        public void EveryRuntimeComponentAndAssetClassHasItsOwnScriptFile()
        {
            var classesWithScript = AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets/_Project" })
                .Select(g => AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(s => s != null)
                .Select(s => s.GetClass())
                .Where(t => t != null)
                .ToHashSet();

            var missing = typeof(Fifini.Runtime.SimulationHost).Assembly.GetTypes()
                .Where(t => typeof(MonoBehaviour).IsAssignableFrom(t) || typeof(ScriptableObject).IsAssignableFrom(t))
                .Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition)
                .Where(t => !classesWithScript.Contains(t))
                .Select(t => t.FullName)
                .OrderBy(n => n)
                .ToList();

            Assert.IsEmpty(missing, "Move each of these classes into a .cs file with the same name as the class: " +
                                    string.Join(", ", missing));
        }
    }
}
