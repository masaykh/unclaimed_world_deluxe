using System.Reflection;
using System.Runtime.CompilerServices;
using Kensei.Dev;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using UWGame.ClientSide;
using UWGame.Mods;
using UWGame.SimSide.Collisions;
using UWGame.SimSide.Systems.Triggers;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class DebugRangesTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private List<VertexPositionColor> vertices = null!;
    private List<VertexPositionColor> previousVertices = null!;
    private MapClient map = null!;

    [TestInitialize]
    public void Setup()
    {
        vertices = (List<VertexPositionColor>)typeof(Shape).GetField("s_line2DVertices", Static)!.GetValue(null)!;
        previousVertices = vertices.ToList();
        vertices.Clear();
        map = (MapClient)RuntimeHelpers.GetUninitializedObject(typeof(MapClient));
        map.mapWindowWidth = 100;
        map.mapWindowHeight = 80;
        typeof(MapClient).GetField("mapWindowWorldPosition", Instance)!.SetValue(map, new Vector2(100, 200));
    }

    [TestCleanup]
    public void Cleanup()
    {
        vertices.Clear();
        vertices.AddRange(previousVertices);
    }

    private static Trigger Circle(Vector3 location, float radius)
    {
        var trigger = new Trigger();
        typeof(Trigger).GetField("fixedLocation", Instance)!.SetValue(trigger, location);
        typeof(Trigger).GetField("range", Instance)!.SetValue(trigger, radius);
        return trigger;
    }

    private void Draw(Trigger trigger) =>
        typeof(DebugMod).GetMethod("DrawTriggerRange", Static)!.Invoke(null, new object[] { map, trigger });

    [TestMethod]
    public void CircularTriggerUsesItsActualRadiusAndScreenOffset()
    {
        Draw(Circle(new Vector3(150, 240, 0), 20));

        Assert.IsNotEmpty(vertices);
        foreach (var vertex in vertices)
        {
            Assert.AreEqual(Color.Magenta, vertex.Color);
            Assert.AreEqual(20f, Vector2.Distance(new Vector2(50, 40), new Vector2(vertex.Position.X, vertex.Position.Y)), 0.001f);
        }
    }

    [TestMethod]
    public void RectangleUsesActualAreaInsteadOfCircularRange()
    {
        var trigger = Circle(new Vector3(500, 500, 0), 100);
        typeof(Trigger).GetField("area", Instance)!.SetValue(trigger,
            new CollideShape2D(new Vector2(110, 220), new Vector2(130, 250)));
        Draw(trigger);

        Assert.HasCount(8, vertices);
        CollectionAssert.AreEquivalent(new[] { new Vector2(10, 20), new Vector2(30, 20), new Vector2(30, 50), new Vector2(10, 50) },
            vertices.Select(v => new Vector2(v.Position.X, v.Position.Y)).Distinct().ToArray());
        Assert.IsTrue(vertices.All(v => v.Color == Color.Magenta));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DrivenVehicleTriggerUsesCyanForBothAreaShapes(bool rectangle)
    {
        var trigger = Circle(new Vector3(150, 240, 0), 20);
        trigger.TriggerType = new TriggerType { IsDrivenVehicle = true };
        if (rectangle)
            typeof(Trigger).GetField("area", Instance)!.SetValue(trigger,
                new CollideShape2D(new Vector2(110, 220), new Vector2(130, 250)));

        Draw(trigger);
        Assert.IsNotEmpty(vertices);
        Assert.IsTrue(vertices.All(v => v.Color == Color.Cyan));
    }

    [TestMethod]
    public void PartiallyVisibleTriggerIsDrawnEvenWhenItsCenterIsOffscreen()
    {
        Draw(Circle(new Vector3(90, 240, 0), 20));
        Assert.IsNotEmpty(vertices);
    }

    [TestMethod]
    public void OffscreenAndZeroRadiusTriggersProduceNoGeometry()
    {
        Draw(Circle(new Vector3(300, 240, 0), 20));
        Draw(Circle(new Vector3(150, 240, 0), 0));
        var rectangle = Circle(Vector3.Zero, 10);
        typeof(Trigger).GetField("area", Instance)!.SetValue(rectangle,
            new CollideShape2D(new Vector2(300, 300), new Vector2(320, 320)));
        Draw(rectangle);
        Assert.IsEmpty(vertices);
    }

    [TestMethod]
    public void OverlayDrawsOnlyRegisteredTriggers()
    {
        var registered = Circle(new Vector3(150, 240, 0), 20);
        var updater = new UWGame.SimSide.Systems.SleepyUpdater<Trigger>();
        var scheduled = (List<Trigger>)typeof(UWGame.SimSide.Systems.SleepyUpdater<Trigger>)
            .GetField("listOfNonSleepingItems", Instance)!.GetValue(updater)!;
        scheduled.Add(registered);
        var system = (TriggerSystem)RuntimeHelpers.GetUninitializedObject(typeof(TriggerSystem));
        typeof(TriggerSystem).GetField("allTriggers", Instance)!.SetValue(system,
            new SortedList<TriggerPriority, UWGame.SimSide.Systems.SleepyUpdater<Trigger>> { [TriggerPriority.Normal] = updater });
        var previousSim = UWGame.The.Sim;
        try
        {
            UWGame.The.Sim = (UWGame.SimSide.Sim)RuntimeHelpers.GetUninitializedObject(typeof(UWGame.SimSide.Sim));
            UWGame.The.Sim.TriggerSystem = system;
            DebugMod.DrawTriggerRanges(map);
            Assert.IsNotEmpty(vertices);
            Assert.IsTrue(vertices.All(v => Math.Abs(Vector2.Distance(new Vector2(50, 40), new Vector2(v.Position.X, v.Position.Y)) - 20f) < 0.001f));
            scheduled.Clear();
            vertices.Clear();
            DebugMod.DrawTriggerRanges(map);
            Assert.IsEmpty(vertices);
        }
        finally
        {
            UWGame.The.Sim = previousSim;
        }
    }

    [TestMethod]
    public void RangesLegendNamesEveryDisplayedShape()
    {
        var overlays = (string[][])typeof(DebugMod).GetField("Overlays", Static)!.GetValue(null)!;
        int index = Array.FindIndex(overlays, row => row[0] == "overlayRanges");
        Assert.IsGreaterThanOrEqualTo(0, index);
        string legend = (string)typeof(DebugMod).GetMethod("OverlayDescription", Static)!.Invoke(null, new object[] { index })!;
        StringAssert.Contains(legend, WindowSystem.Label.ToLabel("RANGES", "#COLORHEADERDARK"));
        foreach (var (name, color, description) in new[]
        {
            ("Yellow", new Color(135, 105, 0), "dashed circle: attack range"),
            ("Orange", new Color(160, 80, 0), "lines: attack cone"),
            ("Red", new Color(180, 0, 0), "circle: aggro range"),
            ("Green", new Color(0, 110, 0), "circle: assistance range"),
            ("White", new Color(80, 80, 80), "circle: vision range"),
            ("Cyan", new Color(0, 110, 120), "area: driven-vehicle trigger"),
            ("Magenta", new Color(150, 0, 150), "area: other active triggers")
        })
            StringAssert.Contains(legend, WindowSystem.Label.ToLabel(name, color) + " " + description + " \n");
        StringAssert.Contains(legend, "--------------- \n");
    }
}
