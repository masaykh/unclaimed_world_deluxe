using System.Runtime.CompilerServices;
using UWGame.Control;

namespace UnclaimedWorld.Test;

internal static class TestObjects
{
    /// <summary>
    /// A Controller made without its constructor. MonoGame's GameComponent has a finalizer that ends
    /// in Controller.UnloadContent, which throws on a blank one; on the finalizer thread that kills
    /// the test host and every test still to run. So it is never finalized.
    /// </summary>
    public static Controller BlankController()
    {
        var controller = (Controller)RuntimeHelpers.GetUninitializedObject(typeof(Controller));
        GC.SuppressFinalize(controller);
        return controller;
    }
}
