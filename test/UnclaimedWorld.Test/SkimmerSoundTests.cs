using System.Collections;
using System.Reflection;
using UWGame;
using UWGame.Client.Audio;
using UWGame.ClientSide;
using UWGame.ClientSide.Renderables;
using UWGame.SimSide;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.AllGameData;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Body;
using Xclna.Xna.Animation;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class SkimmerSoundTests
{
    private static readonly Type EnvelopeType = typeof(Renderable).GetNestedType("ParallelAnimationSound", BindingFlags.NonPublic)!;
    private static readonly MethodInfo Select = EnvelopeType.GetMethod("SelectAnimation")!;
    private static readonly MethodInfo Advance = EnvelopeType.GetMethod("Advance")!;

    private static object Envelope(float volume)
    {
        object envelope = Activator.CreateInstance(EnvelopeType, nonPublic: true)!;
        EnvelopeType.GetField("Volume")!.SetValue(envelope, volume);
        return envelope;
    }

    private static float Volume(object envelope) => (float)EnvelopeType.GetField("Volume")!.GetValue(envelope)!;
    private static void SelectAnimation(object envelope, AnimConditionInfo animation) => Select.Invoke(envelope, new object[] { animation });
    private static bool Step(object envelope, float elapsed) => (bool)Advance.Invoke(envelope, new object[] { elapsed })!;

    [TestMethod]
    public void TakeoffToFlightKeepsFadeProgressAndLandingFadesOutInOneAndAHalfSeconds()
    {
        var takeoff = new AnimConditionInfo { SoundFadeInSeconds = 1.5f };
        var flight = new AnimConditionInfo();
        var landing = new AnimConditionInfo { SoundFadeOutSeconds = 1.5f };
        object envelope = Envelope(0f);

        SelectAnimation(envelope, takeoff);
        Assert.IsFalse(Step(envelope, 0.75f));
        Assert.AreEqual(0.5f, Volume(envelope), 0.0001f);
        SelectAnimation(envelope, flight);
        Assert.AreEqual(0.5f, Volume(envelope), 0.0001f);
        Assert.IsTrue(Step(envelope, 0.75f));
        Assert.AreEqual(1f, Volume(envelope), 0.0001f);
        SelectAnimation(envelope, landing);
        Assert.IsFalse(Step(envelope, 0.75f));
        Assert.AreEqual(0.5f, Volume(envelope), 0.0001f);
        SelectAnimation(envelope, landing);
        Assert.IsTrue(Step(envelope, 0.75f));
        Assert.AreEqual(0f, Volume(envelope), 0.0001f);
    }

    [TestMethod]
    public void InterruptedLandingReversesFromCurrentVolume()
    {
        var landing = new AnimConditionInfo { SoundFadeOutSeconds = 1.5f };
        var takeoff = new AnimConditionInfo { SoundFadeInSeconds = 1.5f };
        object envelope = Envelope(1f);
        SelectAnimation(envelope, landing);
        Step(envelope, 0.75f);
        SelectAnimation(envelope, takeoff);
        Assert.AreEqual(0.5f, Volume(envelope), 0.0001f);
        Assert.IsTrue(Step(envelope, 0.75f));
        Assert.AreEqual(1f, Volume(envelope), 0.0001f);
    }

    [TestMethod]
    public void ReconciliationReusesTheSoundStateAndPrefersLandingWhenRequestsOverlap()
    {
        var sound = new SoundData { KeyName = "test-engine" };
        var soundSet = new RandomSoundAndAnimationSet();
        typeof(RandomSoundAndAnimationSet).GetProperty("SoundData")!.SetValue(soundSet, new[] { sound });
        var flight = new AnimConditionInfo { SoundAndAnimationSet = soundSet };
        var landing = new AnimConditionInfo { SoundAndAnimationSet = soundSet, SoundFadeOutSeconds = 1.5f };
        var renderable = new Renderable(null!, new RenderableType());
        var sounds = (IDictionary)typeof(Renderable).GetField("parallelAnimationSounds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderable)!;
        object state = Envelope(0f);
        EnvelopeType.GetField("Data")!.SetValue(state, sound);
        EnvelopeType.GetField("Animation")!.SetValue(state, flight);
        sounds.Add(sound, state);

        // A silent, completed envelope requires no audio device and must not be started again.
        renderable.UpdateParallelAnimationSounds(new[] { flight, landing });
        Assert.AreSame(state, sounds[sound]);
        Assert.AreSame(landing, EnvelopeType.GetField("Animation")!.GetValue(state));
        Assert.AreEqual(0f, Volume(state));
        Assert.IsNull(EnvelopeType.GetField("Instance")!.GetValue(state));
    }

    [TestMethod]
    public void SkimmerConditionsBindOneLoopToStartFlightAndStop()
    {
        var types = new List<EntityType>();
        bool addedBody = !GameData.Instance.AllBodyTypes.ContainsKey("mulevehicle");
        if (addedBody)
            GameData.Instance.AllBodyTypes["mulevehicle"] = new BodyType("mulevehicle");
        try
        {
            typeof(BaseDataLoader).GetMethod("InitMiscEntityTypes", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { types });
            RenderAsModelType model = types.Single(t => t.KeyName == "entity:skimmer").RenderableType.RenderAsModelType;
            var startRequest = new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Pre, (int)AnimModifier.Right, (int)AnimModifier.Slow) };
            var stopRequest = GoalTakeoff.LandingAnimationConditions().First();
            AnimConditionInfo start = model.FindBestParallelAnimInfo(startRequest);
            AnimConditionInfo flight = model.FindBestParallelAnimInfo(GoalFlyToPosition.AirborneAnimationCondition());
            AnimConditionInfo stop = model.FindBestParallelAnimInfo(stopRequest);
            foreach (var animation in new[] { start, flight, stop })
                CollectionAssert.AreEqual(new[] { "skimmer" }, animation.SoundAndAnimationSet.Sounds);
            Assert.AreEqual(Looping.Yes, start.SoundLooping);
            Assert.AreEqual(Looping.Yes, flight.Looping);
            Assert.AreEqual(Looping.Yes, stop.SoundLooping);
            Assert.AreEqual(1.5f, start.SoundFadeInSeconds);
            Assert.AreEqual(1.5f, stop.SoundFadeOutSeconds);
            Assert.AreEqual(Looping.No, start.Looping);
            Assert.AreEqual(Looping.No, stop.Looping);

            var leftRequest = new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Pre, (int)AnimModifier.Left, (int)AnimModifier.Slow) };
            AnimConditionInfo leftStart = model.FindBestParallelAnimInfo(leftRequest);
            Assert.AreEqual(3f, (2.6766666f - 0.0374995f) / start.SpeedFactor, 0.0001f);
            Assert.AreEqual(3f, (2.68f - 0.075f) / leftStart.SpeedFactor, 0.0001f);
            Assert.AreEqual(1f, stop.SpeedFactor);
        }
        finally
        {
            if (addedBody)
                GameData.Instance.AllBodyTypes.Remove("mulevehicle");
        }
    }

    [TestMethod]
    public void SkimmerCargoDoorConditionsOpenAndReverseTheSameClip()
    {
        var types = new List<EntityType>();
        bool addedBody = !GameData.Instance.AllBodyTypes.ContainsKey("mulevehicle");
        if (addedBody)
            GameData.Instance.AllBodyTypes["mulevehicle"] = new BodyType("mulevehicle");
        try
        {
            typeof(BaseDataLoader).GetMethod("InitMiscEntityTypes", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { types });
            RenderAsModelType model = types.Single(t => t.KeyName == "entity:skimmer").RenderableType.RenderAsModelType;
            var openRequest = GoalTakeoff.CargoDoorCondition(false);
            var closeRequest = GoalTakeoff.CargoDoorCondition(true);
            AnimConditionInfo open = model.FindBestParallelAnimInfo(openRequest);
            AnimConditionInfo close = model.FindBestParallelAnimInfo(closeRequest);

            foreach (AnimConditionInfo animation in new[] { open, close })
            {
                CollectionAssert.AreEqual(new[] { "open_for_loading" }, animation.SoundAndAnimationSet.BaseAnimations);
                Assert.AreEqual(StartingPoint.Current, animation.StartingPoint);
                Assert.AreEqual(BlendMode.Additive, animation.BlendMode);
                Assert.AreEqual(Looping.No, animation.Looping);
                Assert.IsTrue(animation.HoldOnExit);
            }
            Assert.AreEqual(Playback.Forwards, open.Playback);
            Assert.AreEqual(Playback.Backwards, close.Playback);
        }
        finally
        {
            if (addedBody)
                GameData.Instance.AllBodyTypes.Remove("mulevehicle");
        }
    }
}
