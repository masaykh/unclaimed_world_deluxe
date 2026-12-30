using System.Reflection;
using System.Xml.Serialization;
using UWGame;
using UWGame.Control.Commands;
using UWGame.SimSide;
using UWGame.SimSide.Allegiances;
using UWGame.SimSide.Commands;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Overland;
using UWGame.SimSide.Overland.Missions;
using UWGame.SimSide.Overland.Missions.Templates;
using UWGame.SimSide.XmlCollections;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class MissionCommandReplayTests
{
    [TestMethod]
    public void MissionCommandsRetainLocationsRouteAndVehicleInReplayXml()
    {
        var start = new MissionStopTemplate(false)
        {
            TravelLocation = new TravelLocation(1, 2, null, null)
        };
        var destination = new MissionStopTemplate(false)
        {
            TravelLocation = new TravelLocation(5, 6, 7, 8)
        };
        start.TravelAction = new TravelActionTemplate(start, destination)
        {
            UsesAirRoute = true, Distance = 16.25, Bearing = 1.5
        };
        destination.Actions.Enqueue(new UnloadActionTemplate(destination, false));
        var template = new MissionTemplate
        {
            Allegiance = 2, OwnerID = 11, StartMissionStopTemplate = start,
            TransportationType = new TransportationTemplate
            {
                Vehicles = new List<Pair<string, int>> { new Pair<string, int>("entity:skimmer", 1) }
            }
        };
        var create = new CreateMission
        {
            MissionTemplate = 22, OwnerID = 33,
            Vehicles = new SerializableDictionary<string, List<long>>
            {
                { "entity:skimmer", new List<long> { 44 } }
            }
        };
        var serializer = new XmlSerializer(typeof(List<Command>));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, new List<Command> { new CreateMissionTemplate(template), create });
        using var reader = new StringReader(buffer.ToString());
        var restored = (List<Command>)serializer.Deserialize(reader)!;

        Assert.HasCount(2, restored);
        var restoredTemplate = ((CreateMissionTemplate)restored[0]).MissionTemplate;
        var restoredStart = restoredTemplate.StartMissionStopTemplate;
        var restoredDestination = restoredStart.TravelAction.ToMissionStop;
        Assert.AreEqual(2L, restoredTemplate.Allegiance);
        Assert.AreEqual(11L, restoredTemplate.OwnerID);
        Assert.AreEqual(1L, restoredStart.TravelLocation.SiteID);
        Assert.AreEqual(2L, restoredStart.TravelLocation.AllegianceID);
        Assert.IsNull(restoredStart.TravelLocation.ExpeditionID);
        Assert.IsNull(restoredStart.TravelLocation.TerminalEntityID);
        Assert.AreEqual(5L, restoredDestination.TravelLocation.SiteID);
        Assert.AreEqual(6L, restoredDestination.TravelLocation.AllegianceID);
        Assert.AreEqual(7L, restoredDestination.TravelLocation.ExpeditionID);
        Assert.AreEqual(8L, restoredDestination.TravelLocation.TerminalEntityID);
        Assert.AreEqual(true, restoredStart.TravelAction.UsesAirRoute);
        Assert.AreEqual(16.25, restoredStart.TravelAction.Distance);
        Assert.AreEqual(1.5, restoredStart.TravelAction.Bearing);
        Assert.HasCount(1, restoredDestination.Actions);
        Assert.IsInstanceOfType<UnloadActionTemplate>(restoredDestination.Actions.Peek());
        Assert.HasCount(1, restoredTemplate.TransportationType.Vehicles);
        Assert.AreEqual("entity:skimmer", restoredTemplate.TransportationType.Vehicles[0].First);
        Assert.AreEqual(1, restoredTemplate.TransportationType.Vehicles[0].Second);
        var restoredCreate = (CreateMission)restored[1];
        Assert.AreEqual(22L, restoredCreate.MissionTemplate);
        Assert.AreEqual(33L, restoredCreate.OwnerID);
        CollectionAssert.AreEqual(new List<long> { 44 }, restoredCreate.Vehicles["entity:skimmer"]);
    }

    [TestMethod]
    public void TradeArrivalTemplateRetainsRoundTripAfterReplay()
    {
        var builder = typeof(PlaceGameEntities).GetMethod("CreateTradeArrivalTemplate", BindingFlags.NonPublic | BindingFlags.Static)!;
        var origin = new TravelLocation(1, 2, 3, null);
        var destination = new TravelLocation(4, 5, 6, 7);
        var template = (MissionTemplate)builder.Invoke(null, new object[]
        {
            (AllegianceID)5, (OwnerID)10, (OwnerID)11, "entity:skimmer", origin, destination
        })!;
        var outbound = template.StartMissionStopTemplate.TravelAction;
        var inbound = outbound.ToMissionStop.TravelAction;
        outbound.UsesAirRoute = true;
        outbound.Distance = 16.25;
        outbound.Bearing = 1.5;
        inbound.UsesAirRoute = true;
        inbound.Distance = 16.25;
        inbound.Bearing = 4.5;

        var serializer = new XmlSerializer(typeof(List<Command>));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, new List<Command> { new CreateMissionTemplate(template) });
        using var reader = new StringReader(buffer.ToString());
        var restored = ((CreateMissionTemplate)((List<Command>)serializer.Deserialize(reader)!)[0]).MissionTemplate;
        var start = restored.StartMissionStopTemplate;
        var delivery = start.TravelAction.ToMissionStop;
        var home = delivery.TravelAction.ToMissionStop;

        Assert.AreEqual(10L, restored.OwnerID);
        Assert.AreEqual(11L, restored.TransportationType.HiredFromOwner);
        Assert.AreEqual("entity:skimmer", restored.TransportationType.Vehicles[0].First);
        Assert.AreEqual(origin, start.TravelLocation);
        Assert.AreEqual(destination, delivery.TravelLocation);
        Assert.AreEqual(origin, home.TravelLocation);
        Assert.IsTrue(home.IsLocked);
        Assert.IsNull(home.TravelAction);
        Assert.AreEqual(true, start.TravelAction.UsesAirRoute);
        Assert.AreEqual(16.25, start.TravelAction.Distance);
        Assert.AreEqual(1.5, start.TravelAction.Bearing);
        Assert.AreEqual(true, delivery.TravelAction.UsesAirRoute);
        Assert.AreEqual(16.25, delivery.TravelAction.Distance);
        Assert.AreEqual(4.5, delivery.TravelAction.Bearing);
        foreach (var stop in new[] { delivery, home })
        {
            Assert.HasCount(2, stop.Actions);
            var actions = stop.Actions.ToArray();
            Assert.IsInstanceOfType<UnloadActionTemplate>(actions[0]);
            Assert.IsInstanceOfType<DisembarkActionTemplate>(actions[1]);
            Assert.IsFalse(actions[0].AllowDeleting);
            Assert.IsFalse(actions[1].AllowDeleting);
        }

        MissionStop.CreateLookupCollection();
        var runtimeStart = new MissionStop(new Mission(), start);
        try
        {
            var runtimeDelivery = runtimeStart.TravelAction.ToMissionStop;
            Assert.HasCount(2, runtimeDelivery.Actions);
            Assert.IsInstanceOfType<UnloadAction>(runtimeDelivery.Actions.Peek());
            Assert.IsNotNull(runtimeDelivery.TravelAction);
            var runtimeHome = runtimeDelivery.TravelAction.ToMissionStop;
            Assert.HasCount(2, runtimeHome.Actions);
            Assert.IsNull(runtimeHome.TravelAction);
        }
        finally
        {
            runtimeStart.Destroy();
        }
    }
}
