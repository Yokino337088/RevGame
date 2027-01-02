// ============================================================
// 本文件由 ABResPathGenerator 自动生成，请勿手改（重新生成会整份覆盖）。
//
// 内容：资源根目录 "Assets/GameRes" 下所有文件夹的「目录前缀」常量。
// 用法：目录前缀与资源名一起交给资源系统（框架内部拼成 "UI/Icon/Hero_1001"）
//       RevResManager.Load<GameObject>(RevResPath.UI_Icon, "Hero_1001", RevResGroup.UI);
//
// 为什么这样设计：
//   · 目录前缀很少变 —— 新增资源不用重新生成，随手写上资源名即可；
//   · const 是编译期常量：目录这一段有编译期保护，写错编译不过；
//   · 两段直接传参即可：框架按「两段增量哈希」算缓存键，
//     命中缓存时不拼字符串、零分配（见 RevResourceSystem\Core\RevResPathUtil.cs）；
//   · 注意："Hero_1001" 那一段仍是普通字符串 ——
//     写错不会编译报错，只会在运行时加载失败（建议从 Project 窗口复制名字）。
// ============================================================
namespace Revolution
{
    /// <summary>资源目录前缀常量（值均以 "/" 结尾；与资源名一起传给 RevResManager）</summary>
    public static class RevResPath
    {
        public const string Art = "Art/";
        public const string Art_Background = "Art/Background/";
        public const string Art_Background_Gal = "Art/Background/Gal/";
        public const string Art_Background_Gal_Chapter01 = "Art/Background/Gal/Chapter01/";
        public const string Art_Background_Gal_Chapter02 = "Art/Background/Gal/Chapter02/";
        public const string Art_Background_Gal_Chapter03 = "Art/Background/Gal/Chapter03/";
        public const string Art_Board = "Art/Board/";
        public const string Art_Boss = "Art/Boss/";
        public const string Art_Boss_Chapter01_Swordman = "Art/Boss/Chapter01_Swordman/";
        public const string Art_Boss_Chapter02_Archer = "Art/Boss/Chapter02_Archer/";
        public const string Art_Boss_Chapter03_MageWater = "Art/Boss/Chapter03_MageWater/";
        public const string Art_Boss_Chapter04_Assassin = "Art/Boss/Chapter04_Assassin/";
        public const string Art_Boss_Chapter05_Shield = "Art/Boss/Chapter05_Shield/";
        public const string Art_Boss_Chapter06_Priest = "Art/Boss/Chapter06_Priest/";
        public const string Art_Characters = "Art/Characters/";
        public const string Art_Characters_Yaya = "Art/Characters/Yaya/";
        public const string Art_Characters_Yaya_Expressions = "Art/Characters/Yaya/Expressions/";
        public const string Art_Characters_Yaya_Idle24 = "Art/Characters/Yaya/Idle24/";
        public const string Art_Combat = "Art/Combat/";
        public const string Art_Combat_Melee = "Art/Combat/Melee/";
        public const string Art_Combat_Projectiles = "Art/Combat/Projectiles/";
        public const string Art_Endless = "Art/Endless/";
        public const string Art_Endless_CardArrow = "Art/Endless/CardArrow/";
        public const string Art_Endless_HeartEye = "Art/Endless/HeartEye/";
        public const string Art_Gal = "Art/Gal/";
        public const string Art_Gal_Portraits = "Art/Gal/Portraits/";
        public const string Art_Gal_Portraits_Adventurer = "Art/Gal/Portraits/Adventurer/";
        public const string Art_Icon = "Art/Icon/";
        public const string Art_Pieces = "Art/Pieces/";
        public const string Art_Pieces_Enemy = "Art/Pieces/Enemy/";
        public const string Art_Pieces_Enemy_Archer = "Art/Pieces/Enemy/Archer/";
        public const string Art_Pieces_Enemy_Assassin = "Art/Pieces/Enemy/Assassin/";
        public const string Art_Pieces_Enemy_Crossbow = "Art/Pieces/Enemy/Crossbow/";
        public const string Art_Pieces_Enemy_HeavySword = "Art/Pieces/Enemy/HeavySword/";
        public const string Art_Pieces_Enemy_MageFire = "Art/Pieces/Enemy/MageFire/";
        public const string Art_Pieces_Enemy_MageWater = "Art/Pieces/Enemy/MageWater/";
        public const string Art_Pieces_Enemy_Priest = "Art/Pieces/Enemy/Priest/";
        public const string Art_Pieces_Enemy_Shield = "Art/Pieces/Enemy/Shield/";
        public const string Art_Pieces_Enemy_Swordman = "Art/Pieces/Enemy/Swordman/";
        public const string Art_Pieces_Helper = "Art/Pieces/Helper/";
        public const string Art_Pieces_Helper_Storm = "Art/Pieces/Helper/Storm/";
        public const string Art_Pieces_Player = "Art/Pieces/Player/";
        public const string Art_Pieces_Player_Archer = "Art/Pieces/Player/Archer/";
        public const string Art_Pieces_Player_Assassin = "Art/Pieces/Player/Assassin/";
        public const string Art_Pieces_Player_Crossbow = "Art/Pieces/Player/Crossbow/";
        public const string Art_Pieces_Player_HeavySword = "Art/Pieces/Player/HeavySword/";
        public const string Art_Pieces_Player_MageFire = "Art/Pieces/Player/MageFire/";
        public const string Art_Pieces_Player_MageWater = "Art/Pieces/Player/MageWater/";
        public const string Art_Pieces_Player_Priest = "Art/Pieces/Player/Priest/";
        public const string Art_Pieces_Player_Shield = "Art/Pieces/Player/Shield/";
        public const string Art_Pieces_Player_Swordman = "Art/Pieces/Player/Swordman/";
        public const string Art_Pvp = "Art/Pvp/";
        public const string Art_Pvp_Duel = "Art/Pvp/Duel/";
        public const string Art_Pvp_Duel_Animations = "Art/Pvp/Duel/Animations/";
        public const string Art_Pvp_Duel_Arcade = "Art/Pvp/Duel/Arcade/";
        public const string Art_Pvp_Duel_Arcade_StrikeFrames = "Art/Pvp/Duel/Arcade/StrikeFrames/";
        public const string Art_Pvp_Duel_Arcade_Yaya = "Art/Pvp/Duel/Arcade/Yaya/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Audio = "Art/Pvp/Duel/Arcade/Yaya/Audio/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Down = "Art/Pvp/Duel/Arcade/Yaya/Down/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Effects = "Art/Pvp/Duel/Arcade/Yaya/Effects/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Flock = "Art/Pvp/Duel/Arcade/Yaya/Flock/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Hit = "Art/Pvp/Duel/Arcade/Yaya/Hit/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Idle = "Art/Pvp/Duel/Arcade/Yaya/Idle/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Jump = "Art/Pvp/Duel/Arcade/Yaya/Jump/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Kick = "Art/Pvp/Duel/Arcade/Yaya/Kick/";
        public const string Art_Pvp_Duel_Arcade_Yaya_LowKick = "Art/Pvp/Duel/Arcade/Yaya/LowKick/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Raven = "Art/Pvp/Duel/Arcade/Yaya/Raven/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Run = "Art/Pvp/Duel/Arcade/Yaya/Run/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Spin = "Art/Pvp/Duel/Arcade/Yaya/Spin/";
        public const string Art_Pvp_Duel_Arcade_Yaya_Talon = "Art/Pvp/Duel/Arcade/Yaya/Talon/";
        public const string Art_Status = "Art/Status/";
        public const string Art_Status_Encircled = "Art/Status/Encircled/";
        public const string Art_Status_EyeBlink = "Art/Status/EyeBlink/";
        public const string Art_Story = "Art/Story/";
        public const string Art_UI = "Art/UI/";
        public const string Art_UI_BattleHud = "Art/UI/BattleHud/";
        public const string Art_UI_ChapterReward = "Art/UI/ChapterReward/";
        public const string Art_UI_ChapterSelect = "Art/UI/ChapterSelect/";
        public const string Art_UI_EndlessBackdrop = "Art/UI/EndlessBackdrop/";
        public const string Art_UI_EndlessMenu = "Art/UI/EndlessMenu/";
        public const string Art_UI_EndlessMenu_Wheat = "Art/UI/EndlessMenu/Wheat/";
        public const string Art_UI_Gal = "Art/UI/Gal/";
        public const string Art_UI_Jade = "Art/UI/Jade/";
        public const string Art_UI_Journey = "Art/UI/Journey/";
        public const string Art_UI_Loading = "Art/UI/Loading/";
        public const string Art_UI_LobbyButtons = "Art/UI/LobbyButtons/";
        public const string Art_UI_MessageBox = "Art/UI/MessageBox/";
        public const string Art_UI_ProjectOpenSource = "Art/UI/ProjectOpenSource/";
        public const string Art_UI_Pvp = "Art/UI/Pvp/";
        public const string Art_UI_PvpDefeat = "Art/UI/PvpDefeat/";
        public const string Art_UI_PvpDuelHud = "Art/UI/PvpDuelHud/";
        public const string Art_UI_PvpDuelHud_Controls = "Art/UI/PvpDuelHud/Controls/";
        public const string Art_UI_PvpDuelHud_Portrait = "Art/UI/PvpDuelHud/Portrait/";
        public const string Art_UI_PvpDuelPrep = "Art/UI/PvpDuelPrep/";
        public const string Art_UI_PvpDuelReplay = "Art/UI/PvpDuelReplay/";
        public const string Art_UI_PvpMenu = "Art/UI/PvpMenu/";
        public const string Art_UI_PvpMenu_GoHud = "Art/UI/PvpMenu/GoHud/";
        public const string Art_UI_PvpMenu_West = "Art/UI/PvpMenu/West/";
        public const string Art_UI_YayaMemories = "Art/UI/YayaMemories/";
        public const string Atlases = "Atlases/";
        public const string Audio = "Audio/";
        public const string Audio_Bgm = "Audio/Bgm/";
        public const string Audio_Bgm_Endless = "Audio/Bgm/Endless/";
        public const string Audio_Sfx = "Audio/Sfx/";
        public const string Audio_Sfx_Boss = "Audio/Sfx/Boss/";
        public const string Audio_Sfx_Boss_Chapter01 = "Audio/Sfx/Boss/Chapter01/";
        public const string Audio_Sfx_Boss_Chapter02 = "Audio/Sfx/Boss/Chapter02/";
        public const string Audio_Sfx_Boss_Chapter03 = "Audio/Sfx/Boss/Chapter03/";
        public const string Audio_Sfx_Boss_Chapter04 = "Audio/Sfx/Boss/Chapter04/";
        public const string Audio_Sfx_Boss_Chapter05 = "Audio/Sfx/Boss/Chapter05/";
        public const string Audio_Sfx_Boss_Chapter06 = "Audio/Sfx/Boss/Chapter06/";
        public const string Audio_Sfx_Boss_Common = "Audio/Sfx/Boss/Common/";
        public const string Audio_Sfx_Endless = "Audio/Sfx/Endless/";
        public const string Audio_Sfx_Helper = "Audio/Sfx/Helper/";
        public const string Audio_Sfx_Helper_Helper = "Audio/Sfx/Helper/Helper/";
        public const string Audio_Sfx_Pvp = "Audio/Sfx/Pvp/";
        public const string Board = "Board/";
        public const string Board_Indicator = "Board/Indicator/";
        public const string Board_Tile = "Board/Tile/";
        public const string ChapterBackground = "ChapterBackground/";
        public const string Characters = "Characters/";
        public const string Characters_Yaya = "Characters/Yaya/";
        public const string Characters_Yaya_Reaction = "Characters/Yaya/Reaction/";
        public const string Config = "Config/";
        public const string Config_Art = "Config/Art/";
        public const string Config_Boss = "Config/Boss/";
        public const string Config_Story = "Config/Story/";
        public const string Config_Yaya = "Config/Yaya/";
        public const string CottageLecture = "CottageLecture/";
        public const string Data = "Data/";
        public const string Effects = "Effects/";
        public const string Effects_Combat = "Effects/Combat/";
        public const string Effects_Helper = "Effects/Helper/";
        public const string Effects_Pvp = "Effects/Pvp/";
        public const string Effects_Pvp_DuelScene = "Effects/Pvp/DuelScene/";
        public const string Endless = "Endless/";
        public const string Endless_Backdrop = "Endless/Backdrop/";
        public const string Endless_Textures = "Endless/Textures/";
        public const string Fonts = "Fonts/";
        public const string Fonts_CJK = "Fonts/CJK/";
        public const string Gal = "Gal/";
        public const string Gal_Stories = "Gal/Stories/";
        public const string HelperTextures = "HelperTextures/";
        public const string Lobby = "Lobby/";
        public const string Material = "Material/";
        public const string Material_Background = "Material/Background/";
        public const string Material_Board = "Material/Board/";
        public const string Material_BossDeath = "Material/BossDeath/";
        public const string Material_Cards = "Material/Cards/";
        public const string Material_Combat = "Material/Combat/";
        public const string Material_Endless = "Material/Endless/";
        public const string Material_Helper = "Material/Helper/";
        public const string Material_Lobby = "Material/Lobby/";
        public const string Material_Pieces = "Material/Pieces/";
        public const string Material_Pvp = "Material/Pvp/";
        public const string Material_Pvp_Board = "Material/Pvp/Board/";
        public const string Material_Pvp_DuelScene = "Material/Pvp/DuelScene/";
        public const string Material_UI = "Material/UI/";
        public const string Material_UI_PvpDuelPrep = "Material/UI/PvpDuelPrep/";
        public const string Material_UI_YayaMemories = "Material/UI/YayaMemories/";
        public const string Pieces = "Pieces/";
        public const string Pieces_Boss = "Pieces/Boss/";
        public const string Pieces_Helper = "Pieces/Helper/";
        public const string Pieces_Unit = "Pieces/Unit/";
        public const string Pvp = "Pvp/";
        public const string UI = "UI/";
        public const string UI_Gal = "UI/Gal/";
        public const string UI_Item = "UI/Item/";
        public const string UI_Item_Card = "UI/Item/Card/";
        public const string UI_Item_Notice = "UI/Item/Notice/";
        public const string UI_Panel = "UI/Panel/";
        public const string UI_Panel_Diagnostics = "UI/Panel/Diagnostics/";
        public const string UI_Panel_Endless = "UI/Panel/Endless/";
        public const string UI_Panel_Loading = "UI/Panel/Loading/";
        public const string UI_Panel_ProjectOpenSource = "UI/Panel/ProjectOpenSource/";
        public const string UI_Panel_Pvp = "UI/Panel/Pvp/";
        public const string UI_Panel_Pvp_DuelHud = "UI/Panel/Pvp/DuelHud/";
        public const string UI_Panel_Pvp_DuelPrep = "UI/Panel/Pvp/DuelPrep/";
        public const string UI_Panel_Pvp_DuelReplay = "UI/Panel/Pvp/DuelReplay/";
        public const string UI_Panel_Pvp_Menu = "UI/Panel/Pvp/Menu/";
        public const string UI_Panel_RewardFoil = "UI/Panel/RewardFoil/";
        public const string UI_Panel_Settings = "UI/Panel/Settings/";
        public const string UI_Panel_Story = "UI/Panel/Story/";
        public const string UI_Panel_Victory = "UI/Panel/Victory/";
        public const string UI_Panel_YayaMemories = "UI/Panel/YayaMemories/";
        public const string UI_Panel_YayaMemories_Book = "UI/Panel/YayaMemories/Book/";
        public const string YayaMemories = "YayaMemories/";
        public const string YayaMemories_Chapter01 = "YayaMemories/Chapter01/";
        public const string YayaMemories_Chapter02 = "YayaMemories/Chapter02/";
        public const string YayaMemories_Chapter03 = "YayaMemories/Chapter03/";
        public const string YayaMemories_Chapter04 = "YayaMemories/Chapter04/";
        public const string YayaMemories_Chapter05 = "YayaMemories/Chapter05/";
        public const string YayaMemories_Chapter06 = "YayaMemories/Chapter06/";
    }
}
