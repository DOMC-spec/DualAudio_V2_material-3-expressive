using DualAudio.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DualAudio.Desktop.Tests;

[TestClass]
public sealed class SingleInstanceTests
{
    [TestMethod]
    public void SecondLaunchOnlyActivatesOwnerAndNewOwnerCanStartAfterExit()
    {
        // Unique synthetic name: never touches a real app, a profile, the registry or an audio device.
        string key = $"DualAudio.Tests.{Guid.NewGuid():N}";
        using var activated = new ManualResetEventSlim();
        using (var first = DesktopInstance.TryAcquire(key, activated.Set))
        {
            Assert.IsNotNull(first);
            using var second = DesktopInstance.TryAcquire(key, () => Assert.Fail("Only the owner can receive activation"));
            Assert.IsNull(second);
            Assert.IsTrue(activated.Wait(TimeSpan.FromSeconds(5)), "A second shortcut did not reopen the owner.");
        }
        using var next = DesktopInstance.TryAcquire(key, () => {});
        Assert.IsNotNull(next, "Normal exit must allow a new owner to start.");
    }
}
