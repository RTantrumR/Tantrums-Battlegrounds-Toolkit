// Written by the S15 packing script from the owner's picture: do not edit by hand.
namespace HsbgCardLookup.Ui
{
    public sealed partial class PanelFrame
    {
        private const int S15GodTL = 0, S15GodTR = 1, S15GodBL = 2, S15GodBR = 3, S15AuraTL = 4, S15AuraTR = 5, S15AuraBL = 6, S15AuraBR = 7, S15PlateTL = 8, S15PlateTR = 9, S15PlateBL = 10, S15PlateBR = 11, S15BevelTL = 12, S15BevelTR = 13, S15BevelBL = 14, S15BevelBR = 15, S15GemTL = 16, S15GemBL = 17, S15GemTR = 18, S15GemBR = 19, S15KeyL = 20, S15KeyR = 21, S15CrownGroup = 22, S15Crown = 23, S15TuskL = 24, S15TuskR = 25, S15Rune = 26, S15FrontTL = 27, S15FrontBL = 28, S15FrontBR = 29, S15Band = 30, S15RailT = 31, S15RailB = 32, S15RailL = 33, S15RailR = 34, S15FillTL = 35, S15FillTR = 36, S15FillBL = 37, S15FillBR = 38, S15LineT = 39, S15LineB = 40, S15LineL = 41, S15LineR = 42, S15GlowTL = 43, S15GlowTR = 44, S15GlowBL = 45, S15GlowBR = 46, S15GlowT = 47, S15GlowB = 48, S15GlowL = 49, S15GlowR = 50, S15GlyphLA = 51, S15GlyphLB = 52, S15GlyphRA = 53, S15GlyphRB = 54, S15DentL = 55, S15DentR = 56, S15ArcL = 57, S15ArcR = 58;
        // Per sprite (in the order of Frames\s15.bin): its rectangle in design units, x, y, width, height, in the
        // coordinates of a top-left corner (the box is x > 0, y > 0) or, for rails and side glow, of a side.
        private static readonly double[][] S15At =
        {
            new[] { -60.294, -75.420, 219.748, 163.866 },      // GodTL
            new[] { -60.714, -77.311, 231.513, 156.933 },      // GodTR
            new[] { -60.924, -61.975, 208.824, 171.218 },      // GodBL
            new[] { -59.454, -61.555, 220.378, 156.303 },      // GodBR
            new[] { -60.294, -75.420, 219.748, 163.866 },      // AuraTL
            new[] { -60.714, -77.311, 231.513, 156.933 },      // AuraTR
            new[] { -60.924, -61.975, 208.824, 171.218 },      // AuraBL
            new[] { -59.454, -61.555, 220.378, 156.303 },      // AuraBR
            new[] { -14.706, -14.706, 35.714, 35.714 },      // PlateTL
            new[] { -14.706, -14.706, 35.714, 35.714 },      // PlateTR
            new[] { -14.706, -14.706, 35.714, 35.714 },      // PlateBL
            new[] { -14.706, -14.706, 35.714, 35.714 },      // PlateBR
            new[] { -14.706, -14.706, 35.714, 35.714 },      // BevelTL
            new[] { -14.706, -14.706, 35.714, 35.714 },      // BevelTR
            new[] { -14.706, -14.706, 35.714, 35.714 },      // BevelBL
            new[] { -14.706, -14.706, 35.714, 35.714 },      // BevelBR
            new[] { -29.832, 60.084, 29.832, 31.092 },      // GemTL
            new[] { -29.832, 60.084, 29.832, 31.092 },      // GemBL
            new[] { -27.311, 59.034, 27.311, 31.092 },      // GemTR
            new[] { -27.311, 59.034, 27.311, 31.092 },      // GemBR
            new[] { -55.620, -48.214, 64.286, 98.529 },      // KeyL
            new[] { -54.044, -47.689, 63.025, 97.479 },      // KeyR
            new[] { -83.277, -67.857, 170.168, 74.160 },      // CrownGroup
            new[] { -28.445, -67.857, 57.353, 74.160 },      // Crown
            new[] { 52.887, -46.429, 53.782, 60.504 },      // TuskL
            new[] { 50.475, -46.429, 53.992, 59.454 },      // TuskR
            new[] { -22.483, -47.479, 46.849, 50.840 },      // Rune
            new[] { -8.824, -10.084, 18.908, 20.168 },      // FrontTL
            new[] { -13.655, -13.655, 3.151, 8.613 },      // FrontBL
            new[] { -13.655, -13.655, 18.908, 15.546 },      // FrontBR
            new[] { 0.000, -22.689, 13.445, 14.916 },      // Band
            new[] { 0.000, -9.244, 33.613, 10.504 },      // RailT
            new[] { 0.000, -11.555, 24.790, 12.395 },      // RailB
            new[] { 0.000, -29.832, 58.403, 29.832 },      // RailL
            new[] { 0.000, -26.891, 55.042, 27.521 },      // RailR
            new[] { -29.832, -9.244, 29.832, 9.244 },      // FillTL
            new[] { -26.891, -9.244, 26.891, 9.244 },      // FillTR
            new[] { -29.832, -11.555, 29.832, 11.555 },      // FillBL
            new[] { -26.891, -11.555, 26.891, 11.555 },      // FillBR
            new[] { 0.000, -9.244, 33.613, 10.504 },      // LineT
            new[] { 0.000, -11.555, 24.790, 12.395 },      // LineB
            new[] { 0.000, -29.832, 58.403, 29.832 },      // LineL
            new[] { 0.000, -26.891, 55.042, 27.521 },      // LineR
            new[] { -84.034, -84.034, 151.261, 151.261 },      // GlowTL
            new[] { -84.034, -84.034, 151.261, 151.261 },      // GlowTR
            new[] { -84.034, -84.034, 151.261, 151.261 },      // GlowBL
            new[] { -84.034, -84.034, 151.261, 151.261 },      // GlowBR
            new[] { 0.000, -84.034, 147.059, 100.840 },      // GlowT
            new[] { 0.000, -84.034, 147.059, 100.840 },      // GlowB
            new[] { -84.034, 0.000, 100.840, 168.067 },      // GlowL
            new[] { -84.034, 0.000, 100.840, 168.067 },      // GlowR
            new[] { -29.832, -11.660, 18.487, 23.319 },      // GlyphLA
            new[] { -29.832, -12.920, 18.487, 25.840 },      // GlyphLB
            new[] { -26.891, -12.080, 17.227, 24.160 },      // GlyphRA
            new[] { -26.891, -13.971, 17.227, 27.941 },      // GlyphRB
            new[] { -19.118, -4.517, 7.563, 9.034 },      // DentL
            new[] { -22.689, -7.038, 11.555, 14.076 },      // DentR
            new[] { -26.471, -47.374, 18.908, 98.739 },      // ArcL
            new[] { -24.160, -48.529, 18.277, 98.739 },      // ArcR
        };
    }
}
