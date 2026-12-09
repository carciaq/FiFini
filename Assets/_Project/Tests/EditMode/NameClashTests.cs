using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Fifini.Tests
{
    /// <summary>
    /// Guards against CS0104 "ambiguous reference" errors: a public Fifini.Core type with the same simple name as a
    /// public type in a UnityEngine.* / Unity.* namespace breaks any Runtime or Editor file that imports both
    /// namespaces (this happened with QualityLevel and DebugOverlay after stage B merged). The editor has every engine
    /// and package assembly loaded, so this check is exhaustive, unlike anything the dotnet tests can do.
    /// </summary>
    public class NameClashTests
    {
        [Test]
        public void CoreTypeNamesDoNotClashWithUnityTypes()
        {
            var coreAssembly = typeof(Fifini.Core.Settings.SimSettings).Assembly;
            var coreTypes = ExportedTopLevel(coreAssembly).ToDictionary(t => t.Name, t => t.FullName);

            var clashes = new SortedSet<string>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm == coreAssembly || asm.IsDynamic) continue;
                foreach (var type in ExportedTopLevel(asm))
                {
                    string ns = type.Namespace ?? "";
                    bool unityNamespace = ns.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                                          ns.StartsWith("UnityEditor", StringComparison.Ordinal) ||
                                          ns.StartsWith("Unity.", StringComparison.Ordinal) || ns == "Unity";
                    if (!unityNamespace) continue;
                    if (coreTypes.TryGetValue(type.Name, out var coreName))
                        clashes.Add($"{coreName} clashes with {type.FullName} ({asm.GetName().Name})");
                }
            }

            Assert.IsEmpty(clashes, "Rename these Core types (they cause CS0104 in files importing both namespaces):\n" +
                                    string.Join("\n", clashes));
        }

        static IEnumerable<Type> ExportedTopLevel(Assembly asm)
        {
            Type[] types;
            try { types = asm.GetExportedTypes(); }
            catch (Exception) { yield break; }   // assemblies that can't be reflected (missing dependencies)
            foreach (var t in types)
                if (t.DeclaringType == null) yield return t;
        }
    }
}
