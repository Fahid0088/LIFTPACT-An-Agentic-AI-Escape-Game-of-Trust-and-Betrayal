using NUnit.Framework;
using LiftPact.Core;

namespace LiftPact.Tests
{
    /// <summary>Tests load the hotel scene straight into a running round. The ones about the menu and the intro turn this off themselves.</summary>
    [SetUpFixture]
    public class FrontEndOffFixture
    {
        [OneTimeSetUp]
        public void SkipFrontEnd() => GameFlow.SkipFrontEnd = true;

        [OneTimeTearDown]
        public void Restore() => GameFlow.SkipFrontEnd = false;
    }
}
