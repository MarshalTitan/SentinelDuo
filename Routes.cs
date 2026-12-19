namespace SentinelDuo;

// Big Fish window inputs from the FFX|V Fish Tracker (see LICENSE-FishTracker.txt).
// Indexed by item ID. Times are Eorzean hours and the weather bands are half-open.
internal sealed record FishRule(uint Id, int Start, int End, int PrevMin, int PrevMax, int Min, int Max);

internal static class Routes
{
    internal static readonly FishRule[] Targets =
    [
        new(33244, 0, 2, 20, 80, 0, 20),     // Lancetfish
        new(52000, 13, 15, 60, 75, 75, 85), // Iron Oxydoras
        new(41408, 14, 16, 20, 25, 40, 80), // Gharlichthys
        new(33241, 0, 2, 60, 70, 70, 80),   // Cinder Surprise
        new(49794, 16, 18, 80, 85, 95, 100),// Purse of Riches
        new(41412, 0, 8, 85, 100, 0, 15),   // Sidereal Whale
        new(52009, 16, 21, 0, 15, 85, 100), // Skyfrond
        new(52011, 8, 13, 20, 40, 10, 20)   // Triple Threat
    ];

    private static int Weather(long unix)
    {
        // Each 4,200-second day has three weather rolls labelled 8, 16 and 0.
        var period = unix % 4200 / 1400;
        uint roll = unchecked((uint)(unix / 4200 * 100 + (period == 2 ? 0 : (period + 1) * 8)));
        roll ^= roll << 11;
        roll ^= roll >> 8;
        return (int)(roll % 100);
    }

    internal static bool Open(uint id, long now)
    {
        foreach (var rule in Targets)
        {
            if (rule.Id != id) continue;
            var hour = now % 4200 / 175;
            var w = Weather(now);
            var prev = Weather(now - 1400);
            return hour >= rule.Start && hour < rule.End && w >= rule.Min && w < rule.Max &&
                prev >= rule.PrevMin && prev < rule.PrevMax;
        }
        return false;
    }

    // Trial sources checked against Sentinel Hub Mounts/Data/Acquisition.json,
    // from FFXIV Collect. One route per mount, not an exhaustive loot table.
    internal static readonly Dictionary<uint, string> Trials = new()
    {
        [22] = "The Bowl of Embers (Extreme)",
        [28] = "The Bowl of Embers (Extreme)",
        [29] = "The Howling Eye (Extreme)",
        [30] = "The Navel (Extreme)",
        [31] = "The Whorleater (Extreme)",
        [40] = "The Striking Tree (Extreme)",
        [43] = "The Akh Afah Amphitheatre (Extreme)",
        [75] = "The Limitless Blue (Extreme)",
        [76] = "Thok ast Thok (Extreme)",
        [78] = "Containment Bay S1T7 (Extreme)",
        [98] = "Containment Bay P1T6 (Extreme)",
        [104] = "Containment Bay Z1T9 (Extreme)",
        [115] = "Emanation (Extreme)",
        [116] = "The Pool of Tribute (Extreme)",
        [144] = "The Jade Stoa (Extreme)",
        [161] = "The Great Hunt (Extreme)",
        [172] = "Hells' Kier (Extreme)",
        [182] = "The Wreath of Snakes (Extreme)",
        [189] = "The Dancing Plague (Extreme)",
        [192] = "The Crown of the Immaculate (Extreme)",
        [217] = "Cinder Drift (Extreme)",
        [226] = "The Seat of Sacrifice (Extreme)",
        [238] = "Castrum Marinum (Extreme)",
        [249] = "The Cloud Deck (Extreme)",
        [306] = "Storm's Crown (Extreme)",
        [315] = "Mount Ordeals (Extreme)",
        [325] = "The Voidcast Dais (Extreme)",
        [332] = "The Abyssal Fracture (Extreme)",
        [345] = "Worqor Lar Dor (Extreme)",
        [346] = "Everkeep (Extreme)",
        [389] = "Recollection (Extreme)",
        [399] = "The Windward Wilds (Extreme)",
        [422] = "Hell on Rails (Extreme)",
        [444] = "The Unmaking (Extreme)",
    };
}
