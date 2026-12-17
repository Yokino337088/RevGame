using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.View;
#endif

namespace RevGame.UI
{
    /// <summary>大厅的标题、菜单、提示和场景立绘使用同一个安全设计框。</summary>
    internal static class GameLobbyLayout
    {
        /// <summary>预留底部入口和呼吸光的位置，让立绘完整落在左栏。</summary>
        private static readonly Rect PortraitZone = Rect.MinMaxRect(.02f, .14f, .40f, .975f);

        /// <summary>角色和主菜单之间的提示起点，使用设计框的归一化坐标。</summary>
        internal const float HintLeft = .418f;

        /// <summary>将左栏换算成相机视口坐标，让场景立绘与界面控件共享边界。</summary>
        internal static Rect PortraitViewport(Vector2 pixels, Rect safeArea)
        {
            Rect frame = GameBattleLayout.FitBoardViewport(pixels, safeArea);
            return new Rect(frame.position + Vector2.Scale(frame.size, PortraitZone.position),
                Vector2.Scale(frame.size, PortraitZone.size));
        }

        /// <summary>绑定时安排大厅标题、左栏入口和收藏提示，旧资源包也使用相同的运行时排版。</summary>
        internal static void ConfigureContent(Transform panel)
        {
            if (panel.Find("title") is RectTransform titleRect && titleRect.TryGetComponent(out Text title))
            {
                titleRect.anchorMin = new Vector2(.59f, .685f);
                titleRect.anchorMax = new Vector2(.98f, .875f);
                titleRect.offsetMin = titleRect.offsetMax = Vector2.zero;

                // 固定单行标题。动态字体按画布缩放取整，旧截断设置会在行高超过盒子时整行丢弃。
                title.resizeTextForBestFit = false;
                title.horizontalOverflow = HorizontalWrapMode.Overflow;
                title.verticalOverflow = VerticalWrapMode.Overflow;
            }

            PlaceBottomEntry(panel.Find("btnMemories") as RectTransform, 32f, new Vector2(324f, 78f));
            PlaceBottomEntry(panel.Find("btnCottageStory") as RectTransform, 376f, new Vector2(236f, 78f));
            PlaceSupportingEntry(panel.Find("btnQuit") as RectTransform);
            PlaceSupportingEntry(panel.Find("btnProjectOpenSource") as RectTransform);
            if (panel.Find("btnCottageStory")?.GetComponentInChildren<Text>(true) is Text cottage)
            {
                // 按功能命名单行入口。剧情名、进度和锁定提示仍由原剧情服务处理。
                cottage.text = "小屋剧情";
            }
            if (panel.Find("btnSettings") is RectTransform settings)
            {
                settings.sizeDelta = new Vector2(86, 86);
            }
            PlaceMemorySpeech(panel.Find("MemorySpeech") as RectTransform);
            PlaceHint(panel.Find("CottageStoryTip") as RectTransform, .19f);
            if (panel.Find("lanInvite") is RectTransform invite)
            {
                // 邀请的两个按钮和标题按原比例缩放到中栏，保留原有点击区域及监听。
                invite.anchorMin = invite.anchorMax = new Vector2(.524f, .49f);
                invite.anchoredPosition = Vector2.zero;
                invite.localScale = new Vector3(.78f, .78f, 1f);
            }
        }

        /// <summary>次级按钮沿原列保留顺序，缩小牌面和字号以突出三个游玩入口。</summary>
        private static void PlaceSupportingEntry(RectTransform entry)
        {
            if (entry == null)
            {
                return;
            }
            entry.localScale = Vector3.one * .72f;
            Text label = entry.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.fontSize = Mathf.Min(label.fontSize, 46);
                label.resizeTextMaxSize = Mathf.Min(label.resizeTextMaxSize, 46);
            }
        }

        /// <summary>沿底边排列入口，为网页复用出来的按钮保留同一行的后续位置。</summary>
        private static void PlaceBottomEntry(RectTransform entry, float x, Vector2 size)
        {
            if (entry == null)
            {
                return;
            }
            entry.anchorMin = entry.anchorMax = entry.pivot = Vector2.zero;
            entry.anchoredPosition = new Vector2(x, 22f);
            entry.sizeDelta = size;
        }

        /// <summary>将提示限制在中栏，让显示和淡出都避开立绘与右栏操作。</summary>
        private static void PlaceHint(RectTransform hint, float y)
        {
            if (hint == null)
            {
                return;
            }
            hint.anchorMin = hint.anchorMax = new Vector2(HintLeft, y);
            hint.pivot = new Vector2(0f, .5f);
            hint.anchoredPosition = Vector2.zero;
            hint.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 414f);
        }

        /// <summary>先把收藏提示放进中栏，再让标题和正文跟随外框并保留固定内边距。</summary>
        private static void PlaceMemorySpeech(RectTransform speech)
        {
            if (speech == null)
            {
                return;
            }

            PlaceHint(speech, .62f);
            // 底图的墨线离矩形边缘还有一段距离。标题和正文共用左右留白，缩窄时由锚点扣除这段距离。
            const float sidePadding = 28f;
            if (speech.Find("Speaker") is RectTransform speaker)
            {
                // 姓名固定一行，给中文字体的实际行高和画布取整预留空间。
                speaker.anchorMin = new Vector2(0f, 1f);
                speaker.anchorMax = Vector2.one;
                speaker.offsetMin = new Vector2(sidePadding, -60f);
                speaker.offsetMax = new Vector2(-sidePadding, -16f);
            }
            if (speech.Find("Line") is RectTransform bodyRect && bodyRect.TryGetComponent(out Text body))
            {
                // 正文在标题下面开始换行。字号给中文首行和标点留出空间，底部保留末行的余量。
                bodyRect.anchorMin = Vector2.zero;
                bodyRect.anchorMax = Vector2.one;
                bodyRect.offsetMin = new Vector2(sidePadding, 19f);
                bodyRect.offsetMax = new Vector2(-sidePadding, -66f);
                body.alignment = TextAnchor.UpperLeft;
                body.fontSize = 23;
                body.horizontalOverflow = HorizontalWrapMode.Wrap;
                body.verticalOverflow = VerticalWrapMode.Truncate;
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取标题与收藏提示的实际排版，以及大厅控件的可见性和落屏边界。</summary>
        internal static object Inspect(Transform panel, LobbySceneView lobby)
        {
            var corners = new Vector3[4];
            var pixels = new Vector2(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height);
            Rect normalized = GameBattleLayout.SafeViewport();
            var safe = new Rect(Vector2.Scale(normalized.position, pixels), Vector2.Scale(normalized.size, pixels));
            Rect contentFrame = GameMobileLayout.ScreenBounds((RectTransform)panel, corners);
            Rect portrait = default;
            bool hasPortrait = lobby != null && lobby.TryGetYayaScreenBounds(out portrait);
            var clipped = new List<string>();
            var outsideFrame = new List<string>();
            var overlapping = new List<string>();
            int checkedControls = 0;
            foreach (Transform child in panel)
            {
                if (!(child is RectTransform control) || !control.gameObject.activeInHierarchy)
                {
                    continue;
                }
                checkedControls++;
                Rect bounds = GameMobileLayout.ScreenBounds(control, corners);
                if (!GameMobileLayout.Contains(safe, bounds))
                {
                    clipped.Add(child.name);
                }
                if (!GameMobileLayout.Contains(contentFrame, bounds))
                {
                    outsideFrame.Add(child.name);
                }
                if (hasPortrait && bounds.Overlaps(portrait))
                {
                    overlapping.Add(child.name);
                }
            }
            var title = panel.Find("title")?.GetComponent<Text>();
            int glyphs = title == null ? 0 : title.cachedTextGenerator.characterCountVisible;
            return new Dictionary<string, object>
            {
                ["width"] = pixels.x,
                ["height"] = pixels.y,
                ["title"] = title == null ? string.Empty : title.text,
                ["titleGlyphs"] = glyphs,
                ["titleLines"] = title == null ? 0 : title.cachedTextGenerator.lineCount,
                ["titleDrawn"] = title != null && title.isActiveAndEnabled && !title.canvasRenderer.cull &&
                    glyphs == title.text.Length && title.cachedTextGenerator.vertexCount >= title.text.Length * 4,
                ["memorySpeech"] = InspectMemorySpeech(panel.Find("MemorySpeech") as RectTransform, corners),
                ["portraitInSafeArea"] = hasPortrait && GameMobileLayout.Contains(safe, portrait),
                ["controlsChecked"] = checkedControls,
                ["controlsOutsideSafeArea"] = clipped,
                ["controlsOutsideContentFrame"] = outsideFrame,
                ["controlsOverlappingPortrait"] = overlapping
            };
        }

        /// <summary>提示激活时读取淡入进度和两个文字框，未显示时返回空值。</summary>
        private static object InspectMemorySpeech(RectTransform speech, Vector3[] corners)
        {
            if (speech == null || !speech.gameObject.activeInHierarchy || !speech.TryGetComponent(out CanvasGroup group))
            {
                return null;
            }
            return new Dictionary<string, object>
            {
                ["opacity"] = group.alpha,
                ["speaker"] = InspectSpeechLabel(speech, "Speaker", corners),
                ["body"] = InspectSpeechLabel(speech, "Line", corners)
            };
        }

        /// <summary>用提示框自己的坐标读取左右边距和实际出图行数，同时核对字体排版所需高度。</summary>
        private static object InspectSpeechLabel(RectTransform speech, string name, Vector3[] corners)
        {
            Text label = speech.Find(name)?.GetComponent<Text>();
            if (label == null)
            {
                return null;
            }

            RectTransform rect = label.rectTransform;
            rect.GetWorldCorners(corners);
            // 屏幕缩放不改变提示框内的设计留白。读实际四角，按十分之一设计单位比较。
            float left = speech.InverseTransformPoint(corners[0]).x - speech.rect.xMin;
            float right = speech.rect.xMax - speech.InverseTransformPoint(corners[2]).x;
            float requiredHeight = label.preferredHeight;
            return new Dictionary<string, object>
            {
                ["leftInset"] = Mathf.Round(left * 10f) / 10f,
                ["rightInset"] = Mathf.Round(right * 10f) / 10f,
                ["lines"] = label.cachedTextGenerator.lineCount,
                ["characters"] = label.cachedTextGenerator.characterCountVisible,
                ["height"] = rect.rect.height,
                ["requiredHeight"] = requiredHeight,
                ["fitsHeight"] = requiredHeight <= rect.rect.height + 1f,
                ["drawn"] = label.isActiveAndEnabled && !label.canvasRenderer.cull &&
                    label.cachedTextGenerator.vertexCount > 0
            };
        }
#endif
    }
}
