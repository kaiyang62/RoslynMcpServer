using RoslynMcp.Core.Services;
using RoslynMcp.Core.Tests.Fakes;
using RoslynMcp.Core.Workspace;

namespace RoslynMcp.Core.Tests.Services;

/// <summary>A small in-memory project with an interface, an abstract base and two implementations.</summary>
internal sealed class GeometrySample
{
    public const string Shapes = """
        namespace Geometry;

        /// <summary>A two dimensional shape.</summary>
        public interface IShape
        {
            double Area();
        }

        public abstract class ShapeBase : IShape
        {
            public abstract double Area();

            public virtual string Describe() => $"Area {Area()}";
        }

        public sealed class Circle(double radius) : ShapeBase
        {
            public double Radius { get; } = radius;

            public override double Area() => Math.PI * Radius * Radius;
        }

        public sealed class Square(double side) : ShapeBase
        {
            public override double Area() => side * side;

            public override string Describe() => "Square";
        }
        """;

    public const string Calculator = """
        namespace Geometry;

        public static class AreaCalculator
        {
            public static double Total(IEnumerable<IShape> shapes) => shapes.Sum(s => s.Area());

            public static double Largest(IEnumerable<IShape> shapes) => shapes.Max(s => s.Area());

            public static double CircleArea(double r) => new Circle(r).Area();
        }
        """;

    private GeometrySample(WorkspaceManager manager)
    {
        Manager = manager;
        var resolver = new SymbolResolver();
        Resolver = resolver;
        Search = new SymbolSearchService(manager);
        Navigation = new SymbolNavigationService(manager, resolver);
        References = new ReferenceService(manager, resolver);
        Documents = new DocumentService(manager, new RoslynMcp.Core.IO.PhysicalFileSystem());
    }

    public static string ShapesPath { get; } = InMemoryFileSystem.PathOf("App/Shapes.cs");

    public static string CalculatorPath { get; } = InMemoryFileSystem.PathOf("App/Calculator.cs");

    public WorkspaceManager Manager { get; }

    public SymbolResolver Resolver { get; }

    public SymbolSearchService Search { get; }

    public SymbolNavigationService Navigation { get; }

    public ReferenceService References { get; }

    public DocumentService Documents { get; }

    public static async Task<GeometrySample> CreateAsync(params (string Path, string Content)[] extraFiles) =>
        new(await TestWorkspaces.LoadSdkProjectAsync([("Shapes.cs", Shapes), ("Calculator.cs", Calculator), .. extraFiles]));
}
