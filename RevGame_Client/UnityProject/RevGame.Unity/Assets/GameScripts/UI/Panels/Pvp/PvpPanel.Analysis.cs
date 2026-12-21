using DG.Tweening;
using RevGame.Pvp.Agent;
using RevGame.View;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战面板中的分析相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpPanel
    {
        /// <summary>分析补间动画，单位为秒。</summary>
        private const float AnalysisTweenSeconds = .65f;
        /// <summary>对战界面场景或预制体中用于分析局内信息栏的节点；对战界面场景或预制体中用于分析黑方遮罩的节点；对战界面场景或预制体中用于分析黑方的节点。</summary>
        private RectTransform _analysisHud, _analysisBlackMask, _analysisBlack;
        /// <summary>保存分析局内信息栏分组，供对战界面读取。</summary>
        private CanvasGroup _analysisHudGroup;
        /// <summary>显示白方胜率底轨，持有当前租约取出的图集副本。</summary>
        private Image _analysisLight;
        /// <summary>负责显示分析黑方标签的文字控件；负责显示分析白方标签的文字控件。</summary>
        private Text _analysisBlackLabel, _analysisWhiteLabel;
        /// <summary>保存分析补间动画的动画引用，供对战界面停止或替换本次播放。</summary>
        private Tween _analysisTween;
        /// <summary>保存已绘制分析，供对战界面读取；保存播过分析，供对战界面读取。</summary>
        private GoPositionAnalysis _paintedAnalysis, _spokenAnalysis;
        /// <summary>保存已显示黑方比例，供对战界面读取。</summary>
        private float _shownBlackRatio;
        /// <summary>当前可清除的建议气泡类型。自动建议过期或手动建议被取消时清屏。</summary>
        private bool _analysisSpeech, _hintSpeech;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>沿用生效入节点层级作为当前分析局内信息栏可见，从同一处读取该值。</summary>
        internal bool AnalysisHudVisible => _analysisHud.gameObject.activeInHierarchy;
        /// <summary>沿用已显示黑方比例作为当前分析黑方比例，从同一处读取该值。</summary>
        internal float AnalysisBlackRatio => _shownBlackRatio;
        /// <summary>沿用文字作为当前分析黑方标签，从同一处读取该值。</summary>
        internal string AnalysisBlackLabel => _analysisBlackLabel.text;
        /// <summary>沿用文字作为当前分析白方标签，从同一处读取该值。</summary>
        internal string AnalysisWhiteLabel => _analysisWhiteLabel.text;
        /// <summary>对战界面读取的分析皮肤已打包，由当前实例提供。</summary>
        internal bool AnalysisSkinPacked => _analysisLight.sprite != null && _analysisLight.sprite.packed;
#endif

        /// <summary>胜率游标跟随裁切边界，不单独启动动画。</summary>
        private RectTransform _rateCursor;

        /// <summary>直接绑定预制体上的分析条，在首帧交接时借用胜率图集。</summary>
        private void BindAnalysisHud()
        {
            _analysisHud = (RectTransform)transform.Find("winRate");
            _analysisHudGroup = _analysisHud.gameObject.AddComponent<CanvasGroup>();
            _analysisHudGroup.blocksRaycasts = false;
            var track = _analysisHud.Find("bar");
            _rateCursor = (RectTransform)track.Find("cursor");
            _analysisLight = track.Find("whiteFill").GetComponent<Image>();
            // 预制体保留底轨用于编辑态预览。运行时只释放租约取出的副本，不能销毁源 Sprite。
            _analysisLight.sprite = null;
            _analysisBlackMask = (RectTransform)track.Find("blackMask");
            _analysisBlack = (RectTransform)_analysisBlackMask.Find("blackFill");
            _analysisBlackLabel = _analysisHud.Find("blackPercent").GetComponent<Text>();
            _analysisWhiteLabel = _analysisHud.Find("whitePercent").GetComponent<Text>();
            ResetAnalysisHud();
        }

        /// <summary>入场只取一次打包 Sprite，黑方使用预制体深色切片。离场先解绑再归还图集。</summary>
        private void BindAnalysisSkin(GameSpriteAtlasService.ScopedAtlasLease atlas)
        {
            ReleaseAnalysisSkin();
            Sprite skin = atlas.GetPackedSprite("PvpWinRateTrack");
            _analysisLight.sprite = skin;
        }

        /// <summary>归还分析皮肤。</summary>
        private void ReleaseAnalysisSkin()
        {
            Sprite skin = _analysisLight.sprite;
            _analysisLight.sprite = null;
            if (skin != null)
            {
                Destroy(skin);
            }
        }

        /// <summary>刷新分析局内信息栏。</summary>
        private void RefreshAnalysisHud(PvpService service, bool playing)
        {
            bool visible = playing && service.AnalysisMode && _analysisLight.sprite != null;
            Show(_analysisHud.gameObject, visible);
            if (!visible)
            {
                _analysisTween?.Kill(false);
                return;
            }

            GoPositionAnalysis result = service.PositionAnalysis;
            // 轮换期间淡显上一次估计。没有有效回复时仅显示破折号。
            _analysisHudGroup.alpha = service.AnalysisFresh ? 1f : .55f;
            if (ReferenceEquals(_paintedAnalysis, result))
            {
                return;
            }
            _paintedAnalysis = result;
            _analysisTween?.Kill(false);
            Set(_analysisBlackLabel, result == null ? "黑 --" : "黑 " + result.BlackPercent + "%");
            Set(_analysisWhiteLabel, result == null ? "白 --" : "白 " + (100 - result.BlackPercent) + "%");
            if (result == null)
            {
                RenderAnalysisRatio(.5f);
                return;
            }

            _analysisTween = DOTween.To(() => _shownBlackRatio, RenderAnalysisRatio, result.BlackPercent / 100f, AnalysisTweenSeconds)
                .SetEase(Ease.OutCubic).SetUpdate(true);
        }

        /// <summary>渲染分析比例。</summary>
        private void RenderAnalysisRatio(float ratio)
        {
            _shownBlackRatio = ratio;
            _rateCursor.anchoredPosition = new Vector2((ratio - .5f) * 648f, 0);
            _analysisBlackMask.anchorMax = new Vector2(ratio, 1);
            // 裁切边跟随比例移动，素材仍和底图一样宽，所以分界处不会出现两个圆角。
            _analysisBlack.anchorMax = new Vector2(ratio > 0 ? 1 / ratio : 1, 1);
            Show(_analysisBlackMask.gameObject, ratio > 0);
        }

        /// <summary>复位分析局内信息栏，结束上一次操作留下的运行状态。</summary>
        private void ResetAnalysisHud()
        {
            _analysisTween?.Kill(false);
            _analysisTween = null;
            _paintedAnalysis = _spokenAnalysis = null;
            _analysisSpeech = _hintSpeech = false;
            Set(_analysisBlackLabel, "黑 --");
            Set(_analysisWhiteLabel, "白 --");
            RenderAnalysisRatio(.5f);
            Show(_analysisHud.gameObject, false);
        }

        /// <summary>新分析复用鸦鸦对话框。换手后旧建议立即隐藏，手动建议仍可覆盖自动对话。</summary>
        private bool RefreshAnalysisSpeech(PvpService service)
        {
            if ((!service.ShowAnalysisAdvice && _analysisSpeech) || (_hintSpeech && service.HintSource.Length == 0))
            {
                _analysisSpeech = _hintSpeech = false;
                _speechTween?.Kill(false);
                Show(_bubble.gameObject, false);
                _portrait.sprite = _idlePortrait;
            }
            GoPositionAnalysis report = service.PositionAnalysis;
            if (!service.ShowAnalysisAdvice || ReferenceEquals(_spokenAnalysis, report))
            {
                return false;
            }
            _spokenAnalysis = report;
            GoAgentAction move = report.Suggestion;
            string point = move.Kind == GoAction.Play ? PvpService.FormatPoint(move.X, move.Y) : "";
            ShowYayaLine(service, report.Cue, point);
            _analysisSpeech = true;
            _hintSpeech = false;
            return true;
        }
    }
}
