using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace LiftPact.Tests
{
    /// <summary>
    /// Non-circularity guard (MasterPrompts/01 §3.1): agent code must not contain the answer to RQ6. Scans every
    /// C# file under Assets/Scripts/Agents for reads of engine truth, persona labels or a betrayer flag.
    /// Only the engine-side claim registry may touch Claim.engineTruth (it declares and fills it for the logs).
    /// </summary>
    public class NonCircularityTests
    {
        private static readonly (Regex pattern, string what)[] Forbidden =
        {
            (new Regex(@"\bengineTruth\b"), "Claim.engineTruth"),
            (new Regex(@"\bpersona\b", RegexOptions.IgnoreCase), "a persona label"),
            (new Regex(@"\bPersona(Kind|Driver|Attempt|KeyAct|Body)?\b"), "a persona type"),
            (new Regex(@"\bisBetrayer\b", RegexOptions.IgnoreCase), "a betrayer flag"),
            (new Regex(@"Experiment\.Current\b"), "the experiment settings (condition / persona)"),
        };

        // Engine-side files inside Agents/: the claim definition and the ShareInformation engine action.
        private static readonly string[] Allowed = { "Beliefs/Claim.cs", "Beliefs/InformationExchange.cs" };

        private static string StripComments(string line)
        {
            int i = line.IndexOf("//", System.StringComparison.Ordinal);
            return i >= 0 ? line.Substring(0, i) : line;
        }

        [Test]
        public void AgentCode_NeverReadsEngineTruthPersonaOrBetrayerFlags()
        {
            string root = Path.Combine(Application.dataPath, "Scripts", "Agents");
            Assert.IsTrue(Directory.Exists(root), root);
            var violations = (from file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                              let rel = file.Substring(root.Length + 1).Replace('\\', '/')
                              where !Allowed.Contains(rel)
                              from numbered in File.ReadAllLines(file).Select((text, n) => (text, n))
                              let code = StripComments(numbered.text)
                              from rule in Forbidden
                              where rule.pattern.IsMatch(code)
                              select $"{rel}:{numbered.n + 1} reads {rule.what}: {numbered.text.Trim()}").ToList();
            Assert.IsEmpty(violations, string.Join("\n", violations));
        }

        [Test]
        public void TheScanItselfCatchesAViolation()
        {
            string code = StripComments("if (claim.engineTruth) trust++; // fine in a comment: engineTruth");
            Assert.IsTrue(Forbidden.Any(r => r.pattern.IsMatch(code)));
            Assert.IsFalse(Forbidden.Any(r => r.pattern.IsMatch(StripComments("// agent code never reads engineTruth"))));
            Assert.IsFalse(Forbidden.Any(r => r.pattern.IsMatch("float loyalty = profile.personality;")), "'personality' is not 'persona'");
        }
    }
}
