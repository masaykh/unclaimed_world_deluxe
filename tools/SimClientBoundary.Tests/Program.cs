using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using UW.Tools.SimClientBoundary;

const string client = @"
namespace UWGame.Common { public class Screen { public int Inherited { get; set; } } }
namespace UWGame.ClientSide {
    public class Client : UWGame.Common.Screen {
        public int Value { get; set; }
        public int this[int index] { get => index; set { } }
        public void Call() { }
        public void Update() { var x = Value; }
    }
}
";
const string sim = @"
using UWGame.ClientSide;
namespace UWGame.SimSide {
    public static class The { public static Client Client { get; set; } }
    public class Sim {
        public void Update() {
            var client = The.Client;
            client.Call();
            client.Value = 2;
            var name = nameof(client.Value);
            var a = client.Value;
            var b = The.Client.Value;
            var c = client.Inherited;
            var d = client[0];
            client.Value += 1;
            client.Value++;
            client[0] = 3;
        }
    }
}
";
var trees = new[] {
    CSharpSyntaxTree.ParseText(client, path: "/repo/base_game/UnclaimedWorld/UWGame/ClientSide/Client.cs"),
    CSharpSyntaxTree.ParseText(sim, path: "/repo/base_game/UnclaimedWorld/UWGame/SimSide/Sim.cs")
};
var compilation = CSharpCompilation.Create("BoundaryTest", trees,
    new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
if (errors.Length != 0) throw new Exception(string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
var diagnostics = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ClientPropertyAnalyzer()))
    .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
var actual = diagnostics.Select(d => d.Location.SourceTree.GetText().ToString(d.Location.SourceSpan)).OrderBy(s => s).ToArray();
var expected = new[] { "client.Value", "The.Client.Value", "client.Inherited", "client[0]", "client.Value", "client.Value" }.OrderBy(s => s).ToArray();
if (!actual.SequenceEqual(expected))
    throw new Exception("Unexpected diagnostics: " + string.Join(", ", actual));

string cleanSim = sim.Replace("            var a = client.Value;", "")
    .Replace("            var b = The.Client.Value;", "")
    .Replace("            var c = client.Inherited;", "")
    .Replace("            var d = client[0];", "")
    .Replace("            client.Value += 1;", "")
    .Replace("            client.Value++;", "");
var cleanTree = CSharpSyntaxTree.ParseText(cleanSim, path: @"C:\repo\base_game\UnclaimedWorld\UWGame\SimSide\Sim.cs");
var cleanCompilation = compilation.ReplaceSyntaxTree(trees[1], cleanTree);
var cleanDiagnostics = cleanCompilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ClientPropertyAnalyzer()))
    .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
if (cleanDiagnostics.Length != 0)
    throw new Exception("Clean simulation reported diagnostics: " + string.Join(", ", cleanDiagnostics));
Console.WriteLine("PASS: client property reads detected; method calls, writes, nameof and client-side reads ignored.");
