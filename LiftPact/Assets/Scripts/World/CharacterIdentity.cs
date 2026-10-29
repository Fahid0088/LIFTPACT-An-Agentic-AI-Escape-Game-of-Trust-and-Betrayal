using UnityEngine;
using LiftPact.Core;

namespace LiftPact.World
{
    /// <summary>
    /// Marks a GameObject as a character (the player or an NPC) and registers it in WorldState.
    /// The id is what every system (events, memory, trust, promises) uses to refer to this character.
    /// </summary>
    public class CharacterIdentity : MonoBehaviour
    {
        public const string PlayerId = "player";

        [SerializeField] private string characterId = PlayerId;
        [SerializeField] private string displayName = "You";

        public string CharacterId => characterId;
        public string DisplayName => displayName;

        public void Configure(string id, string name)
        {
            characterId = id;
            displayName = name;
        }

        private void Awake()
        {
            RoundManager.Instance.World.RegisterCharacter(characterId, displayName);
            RoundManager.Instance.Registry.Register(characterId, WorldObjectRegistry.Character, () => transform.position);
        }
    }
}
