using System;
using UWGame.SimSide.XmlCollections;

namespace UWGame.SimSide.Vehicles;

public class AircraftType
{
	// NEW: minimum working direct parts required to keep this aircraft airborne.
	public SerializableDictionary<string, int> FlightCriticalParts;

	public float MaxVerticalAcceleration;

	public float MaxRollDegreeWhenTurning;

	public float MaxPitchInRadians;

	public float PitchChangeSpeed;

	public float DuctChangeAngleSpeed = (float)Math.PI / 2f;

	public float MaxPropellerSpeed = 30f;

	public float PropellerAcceleration = 4f;

	public float AltitudeForDust = 200f;
}
