using NUnit.Framework;
using LiftPact.World;

namespace LiftPact.Tests
{
    /// <summary>The engine-owns-the-truth rules: every state change is validated by WorldState.</summary>
    public class WorldStateTests
    {
        private WorldEventBus bus;
        private WorldState world;

        [SetUp]
        public void SetUp()
        {
            bus = new WorldEventBus(() => 0f);
            world = new WorldState(bus);
            world.RegisterCharacter("player", "You");
            world.RegisterCharacter("npc_a", "Anna");
            world.RegisterItem("key", "Key", false, "Lounge");
            world.RegisterItem("note", "Note", true, "Lobby");
            world.RegisterDoor("door_gen", "Gen Door", true, "Generator");
            world.SetCharacterRoom("player", "Lobby");
            world.SetCharacterRoom("npc_a", "Lobby");
        }

        private WorldEvent Last => bus.History[bus.History.Count - 1];

        [Test]
        public void PickUp_RequiresSameRoom()
        {
            Assert.IsFalse(world.TryPickUpItem("player", "key", out _));
            world.SetCharacterRoom("player", "Lounge");
            Assert.IsTrue(world.TryPickUpItem("player", "key", out _));
            Assert.IsTrue(world.HasItem("player", "key"));
        }

        [Test]
        public void Evidence_RaisesEvent_WithWitnessesInRoom()
        {
            Assert.IsTrue(world.TryPickUpItem("player", "note", out _));
            Assert.AreEqual(WorldEventType.EvidenceDiscovered, Last.type);
            CollectionAssert.Contains(Last.witnesses, "npc_a");
        }

        [Test]
        public void Witnesses_ExcludeCharactersInOtherRooms()
        {
            world.SetCharacterRoom("npc_a", "Storage");
            world.TryPickUpItem("player", "note", out _);
            CollectionAssert.DoesNotContain(Last.witnesses, "npc_a");
        }

        [Test]
        public void Door_RequiresKey()
        {
            Assert.IsFalse(world.TryUnlockDoor("player", "door_gen", "key", out _));
            Assert.IsTrue(world.IsDoorLocked("door_gen"));
            world.SetCharacterRoom("player", "Lounge");
            world.TryPickUpItem("player", "key", out _);
            Assert.IsTrue(world.TryUnlockDoor("player", "door_gen", "key", out _));
            Assert.IsFalse(world.IsDoorLocked("door_gen"));
        }

        [Test]
        public void Give_RequiresSameRoom_AndTransfersOwnership()
        {
            world.SetCharacterRoom("player", "Lounge");
            world.TryPickUpItem("player", "key", out _);
            Assert.IsFalse(world.TryGiveItem("player", "npc_a", "key", out _));
            world.SetCharacterRoom("npc_a", "Lounge");
            Assert.IsTrue(world.TryGiveItem("player", "npc_a", "key", out _));
            Assert.IsTrue(world.HasItem("npc_a", "key"));
            Assert.IsFalse(world.HasItem("player", "key"));
        }

        [Test]
        public void Install_RequiresHoldingItem()
        {
            Assert.IsFalse(world.TryInstallItem("player", "key", "station", "Lounge", out _));
        }
    }
}
