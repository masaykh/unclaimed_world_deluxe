using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI;
using UWGame.SimSide.AI.Activities;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Allegiances;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

internal static class PassengerPickupTestHelpers
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private static readonly Type Base = typeof(Activity).Assembly.GetType("UWGame.SimSide.AI.Activities.PassengerPickupActivity")!;
    private static readonly Type Aircraft = typeof(Activity).Assembly.GetType("UWGame.SimSide.AI.Activities.AircraftPassengerPickupActivity")!;
    private static readonly Type Ground = typeof(Activity).Assembly.GetType("UWGame.SimSide.AI.Activities.GroundVehiclePassengerPickupActivity")!;
    private static readonly FieldInfo DriverActivity = typeof(Intelligence).GetField("PickupActivity", Instance)!;
    private static readonly FieldInfo PassengerActivity = typeof(Intelligence).GetField("PassengerActivity", Instance)!;
    private static readonly FieldInfo ItineraryField = Base.GetField("PassengerItinerary", Instance)!;

    internal static void ClearActivityLookup()
    {
        Activity.CreateLookupCollection();
        var instance = (ILookUpCollectible)typeof(LookUp<Activity, ActivityID>).GetField("instance", Static)!.GetValue(null)!;
        instance.ClearCollection();
    }

    internal static void SetUpPassenger(Entity passenger)
    {
        if (passenger.Intelligence == null)
        {
            var intelligence = (Intelligence)RuntimeHelpers.GetUninitializedObject(typeof(Intelligence));
            intelligence.Parent = passenger;
            intelligence.Brain = new GoalThink();
            passenger.Components[typeof(Intelligence)] = intelligence;
        }
    }

    internal static void SetUpKnowledge(Entity driver, Entity vehicle)
    {
        Activity.CreateLookupCollection();
        driver.Components ??= new();
        vehicle.Components ??= new();
        if (vehicle.EntityType == null)
            typeof(Entity).GetProperty("EntityType")!.SetValue(vehicle, new EntityType());
        var intelligence = driver.Intelligence;
        if (intelligence == null)
        {
            intelligence = (Intelligence)RuntimeHelpers.GetUninitializedObject(typeof(Intelligence));
            intelligence.Parent = driver;
            intelligence.Allegiance = new Allegiance { SharedKnowledge = new SharedKnowledge { EntityLocks = new() } };
            driver.Components[typeof(Intelligence)] = intelligence;
        }
        var knowledge = intelligence.Allegiance.SharedKnowledge;
        typeof(SharedKnowledge).GetProperty("Allegiance")!.SetValue(knowledge, intelligence.Allegiance);
        knowledge.AllDetectedEntities.Add(vehicle.DetectableID);
    }

    internal static Activity CreateAircraft(Entity driver, Entity vehicle)
    {
        SetUpKnowledge(driver, vehicle);
        return (Activity)Aircraft.GetMethod("GetOrCreate", Static)!.Invoke(null, new object[] { driver, vehicle.EntityID, Point.Zero })!;
    }

    internal static Activity CreateGround(Entity driver, Entity vehicle)
    {
        SetUpKnowledge(driver, vehicle);
        return (Activity)Ground.GetMethod("GetOrCreate", Static)!.Invoke(null, new object[] { driver, vehicle.EntityID })!;
    }

    internal static Activity? GetActivity(Entity driver) => (Activity?)DriverActivity.GetValue(driver.Intelligence);
    internal static Activity? GetPassengerActivity(Entity passenger) => (Activity?)PassengerActivity.GetValue(passenger.Intelligence);
    internal static Activity? ForDriver(Entity driver, EntityID vehicle) => (Activity?)Base.GetMethod("ForDriver", Static)!.Invoke(null, new object[] { driver, vehicle });
    internal static void TellPassengerToGetOff(Entity driver, EntityID vehicle, Entity passenger) => Base.GetMethod("TellPassengerToGetOff", Static)!.Invoke(null, new object[] { driver, vehicle, passenger });
    internal static List<Passenger> Itinerary(Activity activity) => (List<Passenger>)ItineraryField.GetValue(activity)!;
    internal static int WaitingForPassengers(Activity activity, VehicleContainer vehicle) => (int)Base.GetMethod("WaitingForPassengers", Instance)!.Invoke(activity, new object[] { vehicle })!;
    internal static bool ScheduleGround(Activity activity, Passenger passenger) => (bool)Ground.GetMethod("Schedule", Instance)!.Invoke(activity, new object[] { passenger })!;
    internal static void RejectGround(Activity activity, Passenger passenger) => Ground.GetMethod("Reject", Instance)!.Invoke(activity, new object[] { passenger });
    internal static void Call(Activity activity, string method, params object[] args) => Base.GetMethod(method, Instance)!.Invoke(activity, args);
}
