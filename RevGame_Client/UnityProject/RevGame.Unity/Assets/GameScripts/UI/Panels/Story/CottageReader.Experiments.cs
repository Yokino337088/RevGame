using Revolution;
using UnityEngine;

namespace RevGame.UI
{
    /// <summary>小屋阅读期间的两块互动讲板。只改当前读本的演示值，不接入真实设置、温控或决斗会话。</summary>
    internal sealed partial class CottageReader
    {
        /// <summary>试读稿三种示例设备的推荐档，按核显电脑、独显电脑、安卓对局排序。</summary>
        private static readonly RevVisualLevel[] DemoTiers = { RevVisualLevel.Low, RevVisualLevel.High, RevVisualLevel.Medium };
        /// <summary>当前演示设备的下标。翻页和放大都沿用同一份选择。</summary>
        private int Device;
        /// <summary>安卓温度按钮的演示状态，0 至 2 分别是常温、温热、过热。</summary>
        private int Heat;
        /// <summary>桌面示例单独保存垂直同步，切去安卓只隐藏这个开关。</summary>
        private bool _demoSync;
        /// <summary>进入小屋时示范核显电脑手选高清配高、关闭震动。此值仅在读本内存里保留。</summary>
        private RevVisualOptions _demoChoice = new RevVisualOptions(RevVisualLevel.High, RevVisualLevel.High, RevVisualMute.Shake);

        /// <summary>供选中按钮和读本状态查询使用的清晰度，0 表示自动。</summary>
        private int Quality
        {
            get
            {
                return (int)_demoChoice.Quality;
            }
        }

        /// <summary>供选中按钮和读本状态查询使用的特效档，独立于清晰度。</summary>
        private int Effects
        {
            get
            {
                return (int)_demoChoice.Effects;
            }
        }

        /// <summary>沿用框架纯计算逻辑。安卓三档温度依次允许高、中、低，计算结果绝不回写手选值。</summary>
        private RevVisualOptions DemoEffective
        {
            get
            {
                var tier = DemoTiers[Device];
                var limit = Device == 2 ? (RevVisualLevel)((int)RevVisualLevel.High - Heat) : RevVisualLevel.High;
                return _demoChoice.Resolve(tier, tier, limit);
            }
        }

        /// <summary>示意湖面和状态查询共用的实际清晰度，1 至 3 依次为流畅、均衡、高清。</summary>
        private int ActiveQuality
        {
            get
            {
                return (int)DemoEffective.Quality;
            }
        }

        /// <summary>示意箭光和状态查询共用的实际特效档，1 至 3 分别对应低、中、高。</summary>
        private int ActiveEffects
        {
            get
            {
                return (int)DemoEffective.Effects;
            }
        }

        /// <summary>按讲板顺序读取背景、数字、震动、闪光、垂直同步的选择。未知下标视为关闭。</summary>
        private bool Enabled(int index)
        {
            return index == 4 ? _demoSync : (uint)index < 4 && _demoChoice.Enabled((RevVisualMute)(1 << index));
        }

        /// <summary>只有当前页可点的动作才改变示例。返回真时由读本暂停自动翻页，统一重绘正文或放大图。</summary>
        private bool TryExperiment(string action)
        {
            if (Step != "read" || (!string.IsNullOrEmpty(Over) && Over != "zoom") || string.IsNullOrEmpty(action))
            {
                return false;
            }
            // 第九讲的三种顺序可以反复切换，不会把点击发送给实际的网络层。
            if (Num == 8 && (Page == 12 || Page == 13))
            {
                if (action != "frame0" && action != "frame1" && action != "frame2")
                {
                    return false;
                }
                TurnDemo = action[5] - '0';
                return true;
            }
            if (Num != 5 || Page < 8)
            {
                return false;
            }
            // 只接受讲板绘制出的固定动作名，避免无效的档位或隐藏开关混入下次重绘。
            switch (action)
            {
                case "device0":
                case "device1":
                case "device2":
                    Device = action[6] - '0';
                    return true;
                case "q0":
                case "q1":
                case "q2":
                case "q3":
                    _demoChoice = new RevVisualOptions((RevVisualLevel)(action[1] - '0'), _demoChoice.Effects, _demoChoice.Muted);
                    return true;
                case "f0":
                case "f1":
                case "f2":
                case "f3":
                    _demoChoice = new RevVisualOptions(_demoChoice.Quality, (RevVisualLevel)(action[1] - '0'), _demoChoice.Muted);
                    return true;
                case "flag0":
                case "flag1":
                case "flag2":
                case "flag3":
                    int index = action[4] - '0';
                    _demoChoice = _demoChoice.WithEnabled((RevVisualMute)(1 << index), !Enabled(index));
                    return true;
                case "flag4" when Device != 2:
                    _demoSync = !_demoSync;
                    return true;
                case "heat" when Device == 2:
                    Heat = (Heat + 1) % 3;
                    return true;
                case "resetVisual":
                    // 只恢复两项自动和四个表现开关，示例设备、温度与垂直同步保持原样。
                    _demoChoice = default;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>按 1118×534 的讲板坐标放图和热区，父节点负责普通阅读与放大阅读的等比缩放。</summary>
        private void BuildExperiment(Transform parent, bool quality, int pageIndex)
        {
            if (quality)
            {
                BuildQualityBoard(parent);
                return;
            }
            // 未亲手选择时，第十三页先到 21，第十四页改为缺 21。点选后的图片和台词读取同一编号。
            int state = TurnDemo < 0 ? pageIndex - 12 : TurnDemo;
            Art(parent, "Frame" + state, 0, 0, 1118, 534);
            for (int i = 0; i < 3; i++)
            {
                Hit(parent, "frame" + i, 71 + 333 * i, 423, 307, 66);
            }
        }

        /// <summary>选择原稿图层的透明区域。图稿和控件以左上为原点，RawImage 纹理坐标从左下计。</summary>
        private void OptionLayer(Transform parent, int u, int v, int x, int y, int width, int height)
        {
            // OptionSheet 原图宽高均为 1024，裁切只改 UV，复用读本已经加载的纹理。
            const float sheet = 1024f;
            var image = Art(parent, "OptionSheet", x, y, width, height);
            image.uvRect = new Rect(u / sheet, (sheet - v - height) / sheet, width / sheet, height / sheet);
        }

        /// <summary>还原设备、两排档位和开关。按钮读手选值，状态栏和右侧示意图始终读同一份生效结果。</summary>
        private void BuildQualityBoard(Transform parent)
        {
            Art(parent, "OptionBase", 0, 0, 1118, 534);
            for (int i = 0; i < 3; i++)
            {
                int x = 429 + i * 219;
                OptionLayer(parent, i * 212, Device == i ? 64 : 0, x - 4, 22, 212, 64);
                Hit(parent, "device" + i, x, 26, 202, 54);
            }
            // 图集中每排前四格是清晰度，后四格是特效。正常态和选中态各占一排。
            for (int i = 0; i < 4; i++)
            {
                int x = 230 + i * 129;
                OptionLayer(parent, i * 128, Quality == i ? 192 : 128, x - 4, 158, 128, 64);
                OptionLayer(parent, (4 + i) * 128, Effects == i ? 192 : 128, x - 4, 233, 128, 64);
                Hit(parent, "q" + i, x, 162, 117, 51);
                Hit(parent, "f" + i, x, 237, 117, 51);
            }
            // 四个表现开关整行可点。安卓温度和桌面同步互斥，同一位置只生成一个热区。
            for (int i = 0; i < 4; i++)
            {
                int x = 40 + i % 2 * 362;
                int y = 306 + i / 2 * 65;
                OptionLayer(parent, Enabled(i) ? 740 : 640, 466, x + 246, y + 3, 100, 52);
                Hit(parent, "flag" + i, x, y, 345, 58);
            }
            if (Device == 2)
            {
                OptionLayer(parent, 0, 256 + Heat * 68, 36, 433, 360, 68);
                Hit(parent, "heat", 40, 437, 345, 56);
            }
            else
            {
                OptionLayer(parent, 640, _demoSync ? 64 : 0, 36, 433, 360, 64);
                Hit(parent, "flag4", 40, 436, 345, 58);
            }
            Hit(parent, "resetVisual", 773, 439, 304, 56);
            OptionLayer(parent, Device != 2 && _demoSync ? 320 : 0, 466, 408, 437, 320, 52);
            int quality = ActiveQuality;
            int effects = ActiveEffects;
            OptionLayer(parent, 360, 256 + ((int)DemoTiers[Device] - 1) * 54, 41, 98, 260, 54);
            OptionLayer(parent, 620, 256 + (quality - 1) * 54, 582, 98, 240, 54);
            OptionLayer(parent, 860, 256 + (effects - 1) * 54, 887, 98, 164, 54);
            OptionLayer(parent, quality < Quality || effects < Effects ? 660 : 360, 418, 771, 344, 300, 48);
            BuildQualitySample(parent, quality, effects);
        }

        /// <summary>按原稿顺序叠湖面、波纹、危险格、箭光和可选反馈。关闭全部装饰也保留棋子和危险格。</summary>
        private void BuildQualitySample(Transform parent, int quality, int effects)
        {
            OptionLayer(parent, (quality - 1) * 300, 518, 775, 168, 300, 186);
            if (Enabled(0))
            {
                OptionLayer(parent, 0, 704, 775, 254, 300, 92);
            }
            OptionLayer(parent, 300, 704, 775, 254, 300, 92);
            OptionLayer(parent, (effects - 1) * 112, 800, 840, 210, 112, 108);
            if (Enabled(1))
            {
                OptionLayer(parent, 336, 800, 948, 183, 120, 108);
            }
            if (Enabled(3))
            {
                OptionLayer(parent, 456, 800, 897, 196, 120, 108);
            }
            if (Enabled(2))
            {
                OptionLayer(parent, 600, 704, 775, 254, 300, 92);
            }
        }
    }
}
