using UnityEngine;

namespace RevGame.View
{
    /// <summary>远征主将的二维正交分镜。横纵偏移按主将取景半径计，Z 为景别，W 为镜头横滚角。</summary>
    internal static class BossPortraitShot
    {
        /// <summary>一处动作节拍的时间和取景，所有轨道使用同一个 0～1 的非缩放时钟。</summary>
        private readonly struct Key
        {
            /// <summary>该构图到达的归一化时刻。</summary>
            public readonly float Time;
            /// <summary>角色中心的横纵偏移、正交半径倍率和以度计的横滚。</summary>
            public readonly Vector4 Pose;

            /// <summary>同时记录机位、景别和倾角，让武器动作在镜头停顿时落下。</summary>
            public Key(float time, float x, float y, float zoom, float roll)
            {
                Time = time;
                Pose = new Vector4(x, y, zoom, roll);
            }
        }

        /// <summary>入场按章独立分镜。固定机位之间的小间隔是重音，重复构图是给玩家看清角色的停顿。</summary>
        private static readonly Key[][] Entries =
        {
            // 星剑：从银刃左上沿剑锋滑至护手，反打面部，再把披风纳入全身。
            new[] { new Key(0,-.52f,.53f,.67f,-13), new Key(.24f,-.34f,.22f,.60f,-9), new Key(.44f,.19f,-.09f,.75f,5), new Key(.62f,.08f,.10f,.77f,1), new Key(1,0,0,1.03f,0) },
            // 林弓：贴箭头横移到拉弦手，在放弦点反冲，短驻后拉全弓。
            new[] { new Key(0,-.58f,.09f,.64f,-3), new Key(.30f,.37f,.12f,.66f,3), new Key(.43f,.40f,.13f,.61f,4), new Key(.52f,-.17f,.10f,.91f,-4), new Key(.73f,-.09f,.06f,.95f,-1), new Key(1,0,0,1.06f,0) },
            // 镜湖：围绕杖心水晶走一段椭圆。先看杖的左侧反光，再绕到帽檐和眼睛。
            new[] { new Key(0,-.40f,.40f,.70f,-8), new Key(.24f,-.42f,-.17f,.80f,-15), new Key(.50f,.09f,-.26f,.90f,-2), new Key(.75f,.25f,.16f,.83f,8), new Key(1,.02f,.02f,1.03f,0) },
            // 沼泽：沿低位刀背潜行，越过交刃时短甩镜，落在面罩双眼后停稳。
            new[] { new Key(0,.48f,-.30f,.62f,11), new Key(.28f,.28f,-.24f,.62f,8), new Key(.38f,-.35f,.06f,.77f,-10), new Key(.54f,-.08f,.21f,.70f,-3), new Key(.73f,-.08f,.21f,.70f,-3), new Key(1,0,0,.99f,0) },
            // 冰盾：从盾脚沿盾脊仰移到角冠，盾砸地时机位短落一次，保持重量感。
            new[] { new Key(0,-.36f,-.44f,.65f,-3), new Key(.34f,-.29f,.10f,.79f,-3), new Key(.53f,.08f,.35f,.76f,1), new Key(.64f,.03f,-.06f,.89f,-2), new Key(.74f,.01f,.03f,.93f,0), new Key(1,0,0,1.09f,0) },
            // 圣殿：杖心在画幅左缘点亮，沿叶冠抬升，绕回中轴并垂直退到全身。
            new[] { new Key(0,-.41f,.34f,.61f,1), new Key(.24f,-.31f,.52f,.69f,4), new Key(.50f,.17f,.38f,.79f,7), new Key(.72f,.05f,.04f,.86f,0), new Key(1,0,-.03f,1.12f,0) }
        };

        /// <summary>离场从完整主将出发，分别追随断刃、落箭、漩心、泥线、冰屑和杖心余光。</summary>
        private static readonly Key[][] Exits =
        {
            new[] { new Key(0,0,0,.97f,0), new Key(.23f,-.21f,.20f,.75f,4), new Key(.55f,-.35f,.34f,.90f,-6), new Key(1,.05f,-.06f,1.30f,-2) },
            new[] { new Key(0,0,0,.97f,0), new Key(.29f,.14f,.06f,.80f,0), new Key(.57f,-.32f,-.14f,.98f,-7), new Key(1,-.16f,-.28f,1.30f,-4) },
            new[] { new Key(0,0,0,1.01f,0), new Key(.33f,.24f,-.11f,.87f,7), new Key(.69f,-.10f,-.30f,1.10f,12), new Key(1,-.07f,-.16f,1.37f,1) },
            new[] { new Key(0,0,0,.97f,0), new Key(.23f,0,.13f,.78f,-2), new Key(.53f,.16f,-.18f,.91f,4), new Key(1,.06f,-.43f,1.18f,0) },
            new[] { new Key(0,0,0,1.02f,0), new Key(.34f,-.31f,.04f,.76f,-3), new Key(.54f,-.19f,-.09f,.82f,5), new Key(1,.17f,-.20f,1.37f,1) },
            new[] { new Key(0,0,0,1.06f,0), new Key(.34f,.04f,.16f,.91f,0), new Key(.70f,-.34f,.32f,.75f,-4), new Key(1,-.24f,.49f,1.24f,0) }
        };

        /// <summary>每章入场的拍长与退场配置独立，短甩镜与从容的升镜不会被同一时长拉平。</summary>
        private static readonly float[] EntrySeconds = { 3.05f, 2.9f, 3.55f, 2.75f, 3.35f, 3.65f };

        /// <summary>根据章节取得正式入场时长，单位为真实秒。</summary>
        internal static float Duration(int chapter) => EntrySeconds[chapter - 1];

        /// <summary>六张原画中剑锋、箭头、水晶、交刃、盾沿和杖心的局部 UV，跟随精灵变换得出世界发射点。</summary>
        private static readonly Vector2[] WeaponAnchors =
        {
            new Vector2(.10f,.79f), new Vector2(.09f,.59f), new Vector2(.19f,.77f),
            new Vector2(.46f,.33f), new Vector2(.23f,.65f), new Vector2(.20f,.81f)
        };

        /// <summary>返回当前章节的武器挂点，零基数组不会跨章借用上次施法位置。</summary>
        internal static Vector2 Weapon(int chapter) => WeaponAnchors[chapter - 1];

        /// <summary>武器实际发力的分镜序号，与本章取景关键帧使用同一进度。</summary>
        private static readonly int[] ContactKeys = { 2, 3, 2, 2, 3, 2 };
        /// <summary>已由战斗场景登记的六个入场音色，从本章技能音效复用。</summary>
        private static readonly string[] EntryContacts = { "Boss_AstralShards", "Boss_SolarSpears", "Boss_TidalSurge", "Boss_HydraFangs", "Boss_IceFault", "Boss_HaloPulse" };
        /// <summary>各章材质瓦解的落点音色，声音随独立退场轨触发。</summary>
        private static readonly string[] ExitContacts = { "Boss_BlackHole", "Boss_EmberFan", "Boss_Maelstrom", "Boss_SwampMaw", "Boss_Avalanche", "Boss_Sanctuary" };

        /// <summary>分镜进入接触关键帧才提供声音别名；是否已经起播由本次演出自己记录。</summary>
        internal static string ContactAt(int chapter, bool exiting, float time)
        {
            int index = chapter - 1;
            Key key = exiting ? Exits[index][2] : Entries[index][ContactKeys[index]];
            return time < key.Time ? null : (exiting ? ExitContacts : EntryContacts)[index];
        }

        /// <summary>在两个相邻节拍之间平滑过渡；各章的取景路径、停顿和离场方向分别编排。</summary>
        internal static Vector4 Sample(int chapter, bool exiting, float time)
        {
            Key[] track = (exiting ? Exits : Entries)[chapter - 1];
            for (int i = 1; i < track.Length; i++)
            {
                if (time <= track[i].Time)
                {
                    float local = Mathf.InverseLerp(track[i - 1].Time, track[i].Time, time);
                    return Vector4.LerpUnclamped(track[i - 1].Pose, track[i].Pose, local * local * (3f - 2f * local));
                }
            }
            return track[track.Length - 1].Pose;
        }
    }
}
