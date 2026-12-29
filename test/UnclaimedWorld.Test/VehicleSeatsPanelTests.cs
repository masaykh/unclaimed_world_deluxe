using System.Reflection;
using System.Runtime.CompilerServices;
using UWGame.ClientSide.Interface;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Vehicles;
using UWGame.SimSide;
using WindowSystem;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class VehicleSeatsPanelTests
{
    private static VehicleContainer NewVehicle(bool aircraft)
    {
        PassengerOrCargoSlot.CreateLookupCollection();
        GameData.Instance.GUIConstants ??= new GUIConstants();
        var type = new VehicleContainerType
        {
            Aircraft = aircraft ? new AircraftType() : null,
            PassengerOrCargoSlotTypes = new[]
            {
                new PassengerOrCargoSlotType { CargoSlotType = new CargoSlotType(4f) },
                new PassengerOrCargoSlotType { PassengerSlotType = new PassengerSlotType { Comfort = 0.5f }, CargoSlotType = new CargoSlotType() },
                new PassengerOrCargoSlotType { PassengerSlotType = new PassengerSlotType { Comfort = 1f } },
                new PassengerOrCargoSlotType { PassengerSlotType = new PassengerSlotType { IsDriversSeat = true, Comfort = 1f } },
                new PassengerOrCargoSlotType { PassengerSlotType = new PassengerSlotType { Comfort = 0.5f }, CargoSlotType = new CargoSlotType() }
            }
        };
        type.Initialize();
        type.ItemStorageType = new ItemStorageType();
        var parent = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        parent.Components = new();
        typeof(Entity).GetField("id", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(parent, (EntityID)100);
        typeof(Entity).GetProperty("EntityType")!.SetValue(parent, new EntityType { ContainerType = type });
        var vehicle = new VehicleContainer(parent);
        parent.Contains = vehicle;
        return vehicle;
    }

    [TestMethod]
    public void EverySlotIsListedWhenEmpty()
    {
        var seats = VehicleSeatsPanel.Describe(NewVehicle(aircraft: true));

        CollectionAssert.AreEqual(
            new[] { "Pilot seat", "Passenger seat", "Passenger/cargo #1", "Passenger/cargo #2", "Cargo hold" },
            seats.Select(seat => seat.Name).ToArray());
        Assert.IsTrue(seats.All(seat => seat.Occupant == null && seat.Status == "-"));
        Assert.IsNull(seats[0].Cargo);
        Assert.AreEqual("0/2", seats[2].Cargo);
        Assert.AreEqual("0/4", seats[4].Cargo);
        StringAssert.Contains(Label.GetPlainText(seats[2].Tooltip), "Passenger/cargo #1 \n");
        StringAssert.Contains(Label.GetPlainText(seats[2].Tooltip), "--- \nComfort: 50%. ");
        StringAssert.Contains(Label.GetPlainText(seats[2].Tooltip), "--- \nCargo capacity: 2 bulk.");
    }

    [TestMethod]
    public void GroundVehicleHasADriverAndLoadedSlotsShowTheirCargo()
    {
        var vehicle = NewVehicle(aircraft: false);
        vehicle.Slots[0].CargoSlot.BulkCarried = 1.5f;
        var hauler = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        vehicle.Slots[1].CargoSlot.TargetedByHauler = hauler;

        var seats = VehicleSeatsPanel.Describe(vehicle);

        Assert.AreEqual("Awaiting cargo from", seats[2].Status);
        Assert.AreSame(hauler, seats[2].Expected);
        Assert.AreEqual("Driver seat", seats[0].Name);
        Assert.AreEqual("1.5/4", seats[4].Cargo);
        Assert.AreEqual("Holding cargo", seats[4].Status);
    }
}
