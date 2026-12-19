using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace UW.Tools.SimClientBoundary;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClientPropertyAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "SIMCLIENT001";
    private static readonly DiagnosticDescriptor Rule = new DiagnosticDescriptor(
        DiagnosticId, "Simulation reads a client property",
        "Simulation reads client property '{0}'", "SimClientBoundary",
        DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterOperationAction(AnalyzeProperty, OperationKind.PropertyReference);
    }

    private static void AnalyzeProperty(OperationAnalysisContext context)
    {
        var reference = (IPropertyReferenceOperation)context.Operation;
        string path = reference.Syntax.SyntaxTree.FilePath.Replace('\\', '/');
        if (!path.Contains("/base_game/UnclaimedWorld/UWGame/SimSide/", StringComparison.OrdinalIgnoreCase))
            return;

        // The gateway (The.Client or entity.Renderable) belongs to the sim/common side. It is
        // reads on the client object itself, including inherited properties, that matter here.
        if (!IsClientType(reference.Property.ContainingType) && !IsClientType(reference.Instance?.Type))
            return;

        for (IOperation parent = reference.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is INameOfOperation)
                return;
        }

        if (reference.Parent is ISimpleAssignmentOperation assignment && assignment.Target == reference)
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, reference.Syntax.GetLocation(), reference.Property.ToDisplayString()));
    }

    private static bool IsClientType(ITypeSymbol type)
    {
        for (ITypeSymbol current = type; current != null; current = current.BaseType)
        {
            string name = current.ContainingNamespace?.ToDisplayString();
            if (name == "UWGame.ClientSide" || name?.StartsWith("UWGame.ClientSide.", StringComparison.Ordinal) == true ||
                name == "UWGame.Client" || name?.StartsWith("UWGame.Client.", StringComparison.Ordinal) == true)
                return true;
        }
        return false;
    }
}
