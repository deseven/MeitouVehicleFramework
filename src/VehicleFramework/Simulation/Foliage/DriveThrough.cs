namespace VehicleFramework.Vehicles;

/// <summary>
/// The foliage and the map's features without a collision of their own that stay without one for vehicles too (the project owner's choice, made from
/// pictures of all of them): small stones, bones and scrap, thin and soft plants, hanging things. Everything else gets a shape
/// (<see cref="FoliageCollision"/>). By record, not by mesh: the same mesh is a pebble in one record and a boulder in another.
/// </summary>
static class DriveThrough
{
    /// <summary>
    /// Whether vehicles drive through the objects of the record <paramref name="id"/>.
    /// </summary>
    public static bool Has(string id) => Ids.Contains(id);

    static readonly HashSet<string> Ids = [.. """
        51417-Newwworld.mod CUP-PlantLeaf
        5544-Newwworld.mod Cactus_Type01
        5550-Newwworld.mod Cactus_Type03-clustered
        5549-Newwworld.mod Cactus_Type02-clustered
        47954-rebirth.mod rusted drone crooked
        47951-rebirth.mod rusted drone upright
        47955-rebirth.mod rusted drone crooked legless
        51382-Newwworld.mod Human_Skeleton_Part15
        51380-Newwworld.mod Human_Skeleton_Part13
        51383-Newwworld.mod Human_Skeleton_Part16
        51386-Newwworld.mod Human_Skeleton_Part19
        51381-Newwworld.mod Human_Skeleton_Part14
        51384-Newwworld.mod Human_Skeleton_Part17
        51376-Newwworld.mod Human_Skeleton_Part09
        51379-Newwworld.mod Human_Skeleton_Part12
        51385-Newwworld.mod Human_Skeleton_Part18
        48718-Newwworld.mod RoboFoliage8
        48724-Newwworld.mod RoboFoliage14
        48685-Newwworld.mod GreenGlass03
        51370-Newwworld.mod Human_Skeleton_Part04
        51377-Newwworld.mod Human_Skeleton_Part10
        48722-Newwworld.mod RoboFoliage12
        48725-Newwworld.mod RoboFoliage15
        48683-Newwworld.mod GreenGlass01
        48686-Newwworld.mod GreenGlass04
        51369-Newwworld.mod Human_Skeleton_Part02
        51372-Newwworld.mod Human_Skeleton_Part05
        51375-Newwworld.mod Human_Skeleton_Part08
        51378-Newwworld.mod Human_Skeleton_Part11
        48714-Newwworld.mod RoboFoliage4
        48720-Newwworld.mod RoboFoliage10
        48723-Newwworld.mod RoboFoliage13
        48726-Newwworld.mod RoboFoliage16
        5669-Newwworld.mod FOLIAGE_Bouldersmall-brown-inGrass04
        2719-Newwworld.mod FOLIAGE_Bouldersmall20
        3608-Newwworld.mod FOLIAGE_BouldersmallAkakusDark04
        1533078-Newwworld.mod FOLIAGE_ContourStones04 mid tex
        2947-Newwworld.mod FOLIAGE_DUNE-Bouldersmall20
        48684-Newwworld.mod GreenGlass02
        48687-Newwworld.mod GreenGlass05
        51371-Newwworld.mod Human_Skeleton_Part03
        51373-Newwworld.mod Human_Skeleton_Part06
        48712-Newwworld.mod RoboFoliage2
        48715-Newwworld.mod RoboFoliage5
        51367-Newwworld.mod Human_Skeleton_Part01
        51374-Newwworld.mod Human_Skeleton_Part07
        48713-Newwworld.mod RoboFoliage3
        48716-Newwworld.mod RoboFoliage6
        2714-Newwworld.mod FOLIAGE_Bouldersmall15
        3611-Newwworld.mod FOLIAGE_BouldersmallAkakusDark01
        3610-Newwworld.mod FOLIAGE_BouldersmallAkakusDark02
        1533075-Newwworld.mod FOLIAGE_ContourStones01 mid tex
        2944-Newwworld.mod FOLIAGE_DUNE-Bouldersmall15
        5667-Newwworld.mod FOLIAGE_Bouldersmall-brown-inGrass02
        2717-Newwworld.mod FOLIAGE_Bouldersmall18
        1533076-Newwworld.mod FOLIAGE_ContourStones02 mid tex
        2945-Newwworld.mod FOLIAGE_DUNE-Bouldersmall18
        48721-Newwworld.mod RoboFoliage11
        48710-Newwworld.mod RoboFoliage1
        48719-Newwworld.mod RoboFoliage9
        48717-Newwworld.mod RoboFoliage7
        3621-Newwworld.mod Bleached_Skull01
        5668-Newwworld.mod FOLIAGE_Bouldersmall-brown-inGrass03
        55248-Newwworld.mod FOLIAGE_Bouldersmall-white-inGrass02
        2718-Newwworld.mod FOLIAGE_Bouldersmall19
        3609-Newwworld.mod FOLIAGE_BouldersmallAkakusDark03
        1533077-Newwworld.mod FOLIAGE_ContourStones03 mid tex
        2946-Newwworld.mod FOLIAGE_DUNE-Bouldersmall19
        48740-Newwworld.mod FOLIAGE_ContourStones01
        48741-Newwworld.mod FOLIAGE_ContourStones02
        5741-Newwworld.mod foliagerocks_ManyDark Small DUNES002
        2720-Newwworld.mod FOLIAGE_Bouldersmall21
        3607-Newwworld.mod FOLIAGE_BouldersmallAkakusDark05
        1533079-Newwworld.mod FOLIAGE_ContourStones05 mid tex
        2948-Newwworld.mod FOLIAGE_DUNE-Bouldersmall21
        5740-Newwworld.mod foliagerocks_ManyDark Small DUNES01
        5744-Newwworld.mod foliagerocks_ManyDark Small DUNES005
        48709-Newwworld.mod Spong_Plant
        5522-Newwworld.mod LandLICHEN01
        55249-Newwworld.mod FOLIAGE_Bouldersmall-white-inGrass03
        48742-Newwworld.mod FOLIAGE_ContourStones03
        48746-Newwworld.mod FOLIAGE_ContourStones03 tightband
        55250-Newwworld.mod FOLIAGE_Bouldersmall-white-inGrass04
        48743-Newwworld.mod FOLIAGE_ContourStones04
        48744-Newwworld.mod FOLIAGE_ContourStones05
        48747-Newwworld.mod FOLIAGE_ContourStones05 tightband
        5573-Newwworld.mod FloatingSeedPlant02
        5571-Newwworld.mod FloatingSeedPlant01
        51827-Newwworld.mod WaterPlant_B
        5498-Newwworld.mod FOLIAGE__BoneSETPiece02
        48472-Newwworld.mod Spore01_TarsandType
        46970-Newwworld.mod Thorny Plant Singles
        5574-Newwworld.mod Thorny Plant01
        5847-Newwworld.mod FOLIAGE_Plant_KneeLeaf
        5579-Newwworld.mod Lucky Leaf
        5504-Newwworld.mod FOLIAGE__BoneSETPiece08
        5597-Newwworld.mod Branching_Cactus
        5502-Newwworld.mod FOLIAGE__BoneSETPiece06
        49571-Newwworld.mod BulbGrass3D
        5501-Newwworld.mod FOLIAGE__BoneSETPiece05
        5503-Newwworld.mod FOLIAGE__BoneSETPiece07
        56741-Newwworld.mod Gulch_Grassclump_01
        5500-Newwworld.mod FOLIAGE__BoneSETPiece04
        1532244-Newwworld.mod Pink Top Shoot
        50635-Newwworld.mod Sticky Plant01
        5499-Newwworld.mod FOLIAGE__BoneSETPiece03
        4443-Newwworld.mod ForestFern01
        50926-Newwworld.mod ForestFern01 CanyonLands
        5845-Newwworld.mod FanTree
        3241-Newwworld.mod FOLIAGE_Swamp Fern
        5803-Newwworld.mod FOLIAGE_Swamp Fern orange
        5802-Newwworld.mod FOLIAGE_Swamp Ferngrey green
        5557-Newwworld.mod FOLIAGE_Longleaf Ferntype
        4483-Newwworld.mod FOLIAGE_Plant_BananaStyle01GREEN
        4485-Newwworld.mod FOLIAGE_Plant_BananaStyle03GREEN
        2739-Newwworld.mod FOLIAGE_Plant_Beantree01
        5497-Newwworld.mod FOLIAGE__BoneSETPiece01
        51403-Newwworld.mod BigGrassClump OASIS
        5555-Newwworld.mod Prehistorsetail
        1532242-Newwworld.mod Pink Top
        3118-Newwworld.mod FOLIAGE_Plant_ShootCluster01
        3211-Newwworld.mod FOLIAGE_Plant_FanPalm04
        5625-Newwworld.mod FOLIAGE_Plant_Fluffyhead01
        3213-Newwworld.mod FOLIAGE_Plant_FanPalm06
        3392-Newwworld.mod FOLIAGE_AshlandTree-like
        3121-Newwworld.mod FOLIAGE_Plant_ShootCluster04
        57325-Newwworld.mod Gulch_Glow-Plant01
        3212-Newwworld.mod FOLIAGE_Plant_FanPalm05
        3124-Newwworld.mod FOLIAGE_Plant_ShootCluster07
        3119-Newwworld.mod FOLIAGE_Plant_ShootCluster02
        3208-Newwworld.mod FOLIAGE_Plant_FanPalm01
        3122-Newwworld.mod FOLIAGE_Plant_ShootCluster05
        3125-Newwworld.mod FOLIAGE_Plant_ShootCluster08
        3209-Newwworld.mod FOLIAGE_Plant_FanPalm02
        51836-Newwworld.mod YuccaSpiderBush
        3210-Newwworld.mod FOLIAGE_Plant_FanPalm03
        2972-Newwworld.mod FOLIAGE_Swamp Big Leaf
        51834-Newwworld.mod Canyon_CliffPlant01
        3120-Newwworld.mod FOLIAGE_Plant_ShootCluster03
        55254-Newwworld.mod FanTree LightBlue
        3228-Newwworld.mod FOLIAGE_Plant_BananaStyle02-BLUE
        51389-Newwworld.mod PhantomGrass001_SWAMP
        51390-Newwworld.mod PhantomGrass001_SWAMP-no cluster
        14544-Newwworld.mod Spore02
        14558-Newwworld.mod Spore02[Blister]
        14385-Newwworld.mod PhantomGrass001
        14387-Newwworld.mod PhantomGrass002-no cluster
        14543-Newwworld.mod Spore01
        14556-Newwworld.mod Spore01[Blister]
        51829-Newwworld.mod WaterPlant_C_01
        51833-Newwworld.mod WaterPlant_C_01 DEAD
        51832-Newwworld.mod WaterPlant_C_03
        51831-Newwworld.mod WaterPlant_C_02
        51822-Newwworld.mod WaterPlant_A_01
        51823-Newwworld.mod WaterPlant_A_02
        51824-Newwworld.mod WaterPlant_A_03
        5811-Newwworld.mod BigGrassClump
        3243-Newwworld.mod FOLIAGE_Swamp Fern-Stalked
        5800-Newwworld.mod FOLIAGE_Swamp Fern-Stalked LightGreen
        5798-Newwworld.mod FOLIAGE_Swamp Fern-Stalked Orange
        3218-Newwworld.mod FOLIAGE_Plant_FanPalm04-RED
        3216-Newwworld.mod FOLIAGE_Plant_FanPalm06-RED
        14554-Newwworld.mod LandCables01
        55244-Newwworld.mod Pale_BigGrass09
        3221-Newwworld.mod FOLIAGE_Plant_FanPalm01-RED
        3219-Newwworld.mod FOLIAGE_Plant_FanPalm03-RED
        3217-Newwworld.mod FOLIAGE_Plant_FanPalm05-RED
        3220-Newwworld.mod FOLIAGE_Plant_FanPalm02-RED
        5835-Newwworld.mod Ghostown-scrap-pile01
        5671-Newwworld.mod RUIN_MinetownWalls01
        5674-Newwworld.mod RUIN_MinetownWalls04
        5672-Newwworld.mod RUIN_MinetownWalls02
        5673-Newwworld.mod RUIN_MinetownWalls03
        47921-Newwworld.mod __MeshTester Quarry_Scaff_Test
        40561-Newwworld.mod Canyon-Dangler01
        40562-Newwworld.mod Canyon-Dangler02
        40563-Newwworld.mod Canyon-Dangler03
        40564-Newwworld.mod Canyon-Dangler04
        40565-Newwworld.mod Canyon-Dangler05
        64613-Newwworld.mod Ashland Skylink
        3446-D-Newwworld.mod FOLIAGE_PlantBall
        1490-vurt.mod RibCage
        1462-vurt.mod Yucca Plant [Small]
        """.Split('\n').Select(line => line[..line.IndexOf(' ')])];
}
