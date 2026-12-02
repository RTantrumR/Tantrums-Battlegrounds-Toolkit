namespace HsbgCardLookup.Sim
{
    /// <summary>What the card data says about a card, as a fight needs it (reborn and summons start from this).</summary>
    public sealed class SimCard
    {
        public string Id;
        public string Name;
        public int Attack, Health, Tier;
        public ulong Keywords;          // the card's own keywords, as bits of the keyword registry
        public bool Golden;
        /// <summary>The card has text the engine does not act on yet: a fight it is in is approximate.</summary>
        public bool Unmodelled;
        public uint Types;              // minion type bits (SimInput.TypeBits)
        public bool AllTypes;           // the "All" type: counts as every type, but fills one in "your minion types"
        public int Sd1, Sd2;            // script data a fresh copy starts with (a token's own)
        public Effects.CardDef Def;     // compiled definition; null = none (keywords only, shop-only, or unknown)
        public bool IsDeity;            // a Deity card (rules.json deity.mark in its text)
        public bool HasBattlecry;       // a Battlecry minion (card data keyword): it counts for "trigger a Battlecry" even when that does nothing in a fight
    }

    /// <summary>One minion during a fight. A struct: a board is an array of these, copied whole for every run.</summary>
    public struct Minion
    {
        public int Uid;                 // unique within one fight run
        public int Card;                // index into Fight.Cards
        public int Attack, Health;
        public int Tier;                // tavern tier, for the hero damage
        public ulong Keywords;          // bits of the keyword registry
        public int Shields;             // Divine Shield charges
        /// <summary>The attack cursor has passed it this cycle: it waits for the next wrap.</summary>
        public bool Passed;
        public bool Destroyed;          // killed outright (poison), whatever its health
        public int Sd1, Sd2;            // TAG_SCRIPT_DATA_NUM_1/2: the live numbers its text shows
        public int AvengeCount;         // friendly deaths counted towards its Avenge
        public int KilledBy;            // uid of the minion whose damage killed it
        public bool DeathrattleTag, RallyTag;   // has a Deathrattle / Rally (given by an enchantment too)
        public int MaxHealth;           // the most Health it has had (buffs raise it; damage doesn't lower it)
        public int Uses;                // runs of its limited effects this combat
        /// <summary>Effects granted to it: card table index + 1 of the granting definition; negative = only its Deathrattle.</summary>
        public int G1, G2, G3;
        public bool FullReborn;         // its Reborn brings it back with full Health and enchantments (Timewarped Hag)
        public bool Dead => Health <= 0 || Destroyed;
        public bool Has(ulong bit) => (Keywords & bit) != 0;
    }

    /// <summary>One hit about to land on a minion; rules may change the amount before it is applied.</summary>
    public struct Damage
    {
        public int Amount;
        /// <summary>The minion takes this as the target of an attack (not as the attacker hitting back).</summary>
        public bool Defending;
        public int SourceSide, SourceIndex;
    }
}
