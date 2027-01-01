using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using static RevGame.Pvp.AgentLibraryUI;

namespace RevGame.Pvp
{
    /// <summary>晨岚结算使用 422×724 设计坐标。外层保留原安全框、过场动画和复盘事件。</summary>
    public sealed partial class PvpPanel
    {
        // 复用已预热的战斗图集，按名称记录本面板需要的切片。
        private const string ResultPrefix = "MatchResult_";
        // 分数区和两个获胜状态。
        private RectTransform _scoreRows;
        private Image _blackPlate, _whitePlate, _winnerArt, _reviewIcon;
        // 分数、公式、贴目和当前清点阶段都由实时数据驱动。
        private Text _blackSum, _whiteSum, _blackFormula, _whiteFormula, _neutralCount;
        // 标题中的目差和单位保持可变宽度。
        private Text _margin, _unit, _stageLabel;
        // 上一套按钮布局，清点期间不重复更新 SpriteSwap。
        private int _scoreLayout = -1;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取当前实际显示的数据，供模型与玩家入口共用。</summary>
        internal string ScoreCardState()
        {
            if (!_result.activeInHierarchy || _scoreRows == null)
            {
                return "未显示结算";
            }
            string score = _scoreRows.gameObject.activeSelf
                ? $"黑{_blackSum.text} 白{_whiteSum.text} {_neutralCount.text}" : _stageLabel.text;
            return $"{score} 复盘={_previous.gameObject.activeInHierarchy} 切换={_replayExit.gameObject.activeInHierarchy && Service.ReplayStep < 0} 再战={_newGame.gameObject.activeInHierarchy}";
        }
#endif

        /// <summary>按当前预制体的引用定位打包后的精灵。</summary>
        private Sprite ResultSprite(string key)
        {
            return transform.Find("libraryArt/" + ResultPrefix + key).GetComponent<Image>().sprite;
        }

        /// <summary>将双倍烘焙图片还原为设计坐标。</summary>
        private Image ScoreImage(Transform parent, string key, float x, float y)
        {
            var image = Picture(parent, ResultPrefix + key, x - 211, 362 - y);
            image.rectTransform.sizeDelta *= .5f;
            return image;
        }

        /// <summary>动态数值居中，长目差自动缩小以免覆盖单位。</summary>
        private Text ScoreLabel(Transform parent, float x, float y, float width, int size, Color tint)
        {
            var label = Label(parent, _resultText.font, "", x - 211, 362 - y, width, size, true, tint);
            return label;
        }

        /// <summary>首次清点或直接终局时建立固定图层，保留旧文本供读屏与自动化查询。</summary>
        private void BuildScoreCard()
        {
            if (_scoreRows != null)
            {
                return;
            }
            var root = _result.transform;
            var background = root.GetComponent<Image>();
            background.sprite = ResultSprite("Result_Panel");
            background.type = Image.Type.Simple;
            background.color = Color.white;
            _resultText.enabled = false;
            ScoreImage(root, "Result_Divider", 211, 233);
            _scoreRows = MenuNode(root, "scores", 0, 0, 422, 724);
            _blackPlate = ScoreImage(_scoreRows, "Score_Normal", 211, 307.5f);
            _whitePlate = ScoreImage(_scoreRows, "Score_Normal", 211, 417.5f);
            ScoreImage(_scoreRows, "Stone_Black", 67, 291);
            ScoreImage(_scoreRows, "Stone_White", 67, 401);
            ScoreLabel(_scoreRows, 121, 288, 80, 24, Ink).text = "黑方";
            ScoreLabel(_scoreRows, 121, 398, 80, 24, Ink).text = "白方";
            _blackFormula = ScoreLabel(_scoreRows, 153, 327, 207, 18, Ink);
            _whiteFormula = ScoreLabel(_scoreRows, 153, 437, 207, 18, Ink);
            _blackFormula.alignment = _whiteFormula.alignment = TextAnchor.MiddleLeft;
            _blackSum = ScoreLabel(_scoreRows, 328, 306, 109, 36, Ink);
            _whiteSum = ScoreLabel(_scoreRows, 328, 416, 109, 36, Ink);
            ScoreImage(_scoreRows, "Result_Neutral", 211, 493);
            _neutralCount = ScoreLabel(_scoreRows, 211, 493, 122, 20, new Color32(153,86,30,255));
            _stageLabel = ScoreLabel(root, 211, 183, 340, 32, Green);
            _winnerArt = ScoreImage(root, "Title_Black", 129, 183);
            _margin = ScoreLabel(root, 264, 182, 118, 59, new Color32(255,210,103,255));
            _unit = ScoreLabel(root, 349, 188, 48, 34, Paper);
            _unit.text = "目";
            _margin.gameObject.AddComponent<AgentHeadingOutline>();
            _unit.gameObject.AddComponent<AgentHeadingOutline>();
            _reviewIcon = ScoreImage(_previous.transform, "Icon_Review", 144, 359);
            _reviewIcon.rectTransform.anchoredPosition = new Vector2(-68, 4);
            _previous.transform.SetAsLastSibling();
            _next.transform.SetAsLastSibling();
            _newGame.transform.SetAsLastSibling();
            _replayExit.transform.SetAsLastSibling();
        }

        /// <summary>普通目数保留半目精度，清点动画按十分之一目显示。</summary>
        private static string Points(float value)
        {
            return value.ToString("0.#", CultureInfo.InvariantCulture);
        }

        /// <summary>清点阶段只画已计入的棋子、空和贴目，结束时读取正式计分结果。</summary>
        private void PaintScoreCard(GoScore score, float komi, string stage)
        {
            BuildScoreCard();
            bool done = stage == null;
            bool scored = _countCore.EndReason == GoEndReason.Scored;
            var winner = done ? _countCore.Winner : GoSide.Empty;
            bool margin = done && scored && winner != GoSide.Empty;
            Show(_scoreRows.gameObject, scored);
            Show(_winnerArt.gameObject, done);
            Show(_stageLabel.gameObject, !done || !scored);
            Show(_margin.gameObject, margin);
            Show(_unit.gameObject, margin);
            if (done)
            {
                _winnerArt.sprite = ResultSprite(winner == GoSide.Black ? "Title_Black" :
                    winner == GoSide.White ? "Title_White" : "Title_Draw");
                _winnerArt.rectTransform.anchoredPosition = new Vector2(margin ? -82 : 0, 179);
                Set(_margin, Points(Math.Abs(score.DifferenceHalfPoints) / 2f));
            }
            if (!scored)
            {
                _stageLabel.rectTransform.anchoredPosition = Vector2.zero;
                Set(_stageLabel, Service.ResultText());
                return;
            }
            if (!done)
            {
                _stageLabel.rectTransform.anchoredPosition = new Vector2(0, 179);
                Set(_stageLabel, stage);
            }
            var normal = ResultSprite("Score_Normal");
            var leading = ResultSprite("Score_Winner");
            _blackPlate.sprite = winner == GoSide.Black ? leading : normal;
            _whitePlate.sprite = winner == GoSide.White ? leading : normal;
            _blackSum.color = winner == GoSide.Black ? Green : Ink;
            _whiteSum.color = winner == GoSide.White ? Green : Ink;
            Set(_blackFormula, $"{score.BlackStones} 子 + {score.BlackTerritory} 空");
            Set(_whiteFormula, $"{score.WhiteStones} 子 + {score.WhiteTerritory} 空 + {Points(komi)} 贴目");
            Set(_blackSum, score.BlackArea.ToString());
            Set(_whiteSum, Points(score.WhiteArea + komi));
            Set(_neutralCount, $"中立  {score.Neutral} 点");
        }

        /// <summary>复用原按钮和事件，按下态仅换底图，文字与点击区域不缩放。</summary>
        private void ScoreButton(Button button, Text label, string title, float x, float y, bool primary)
        {
            string key = primary ? "Btn_Replay" : "Btn_Secondary";
            button.transition = Selectable.Transition.SpriteSwap;
            button.image.overrideSprite = null;
            button.image.sprite = ResultSprite(key);
            button.image.type = Image.Type.Simple;
            button.image.color = Color.white;
            button.spriteState = new SpriteState { pressedSprite = ResultSprite(key + "_Down") };
            Place(button.transform, x - 211, 362 - y, primary ? 364 : 179, primary ? 79 : 72);
            Place(label.transform, primary && button == _previous ? 24 : 0, 4, primary ? 260 : 164, 56);
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = label.fontSize = primary ? 29 : 22;
            label.resizeTextMinSize = 15;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = primary ? Paper : Ink;
            Set(label, title);
        }

        /// <summary>模型赛才提供换色和切换模式，所有模式均可进入复盘与返回终局。</summary>
        private void RefreshScoreCard(PvpService service, bool replaying)
        {
            BuildScoreCard();
            if (!_counting)
            {
                PaintScoreCard(service.Core.Score, service.Core.Score.KomiHalfPoints / 2f, null);
            }
            bool pair = service.ModelMatch && !replaying;
            Show(_previous.gameObject, !_settling && service.Moves.Count > 0);
            Show(_next.gameObject, !_settling && replaying);
            Show(_replayExit.gameObject, !_settling && (replaying || pair));
            Show(_newGame.gameObject, !_settling && pair);
            Show(_reviewIcon.gameObject, !replaying);
            int layout = replaying ? 2 : pair ? 1 : 0;
            if (_scoreLayout != layout)
            {
                bool switchReplay = _scoreLayout == 2 || replaying;
                _scoreLayout = layout;
                if (replaying)
                {
                    ScoreButton(_previous, _previousLabel, "上一步", 118.5f, 569, false);
                    ScoreButton(_next, _nextLabel, "下一步", 303.5f, 569, false);
                    ScoreButton(_replayExit, _replayExitLabel, "返回终局", 211, 661, true);
                }
                else
                {
                    ScoreButton(_previous, _previousLabel, "复盘棋局", 211, pair ? 569.5f : 603, true);
                    if (pair)
                    {
                        ScoreButton(_replayExit, _replayExitLabel, "切换对战方式", 118.5f, 661, false);
                        ScoreButton(_newGame, _newGameLabel, "交换黑白再战", 303.5f, 661, false);
                    }
                }
                if (switchReplay)
                {
                    // 只在切换复盘与终局工具时进入，逐手推进不会重播成绩卡。
                    RevGame.UI.FrontMotion.Enter(_previous.transform, "panel");
                    RevGame.UI.FrontMotion.Enter(_next.transform, "panel");
                    RevGame.UI.FrontMotion.Enter(_replayExit.transform, "panel");
                    RevGame.UI.FrontMotion.Enter(_newGame.transform, "panel");
                }
            }
            _previous.interactable = !_settling && service.ReplayStep != 0;
            _next.interactable = replaying && service.ReplayStep < service.Moves.Count;
            _replayExit.interactable = !_settling && (replaying || pair);
            _previousLabel.color = !replaying ? Paper : _previous.interactable ? Ink : Green;
            _nextLabel.color = _next.interactable ? Ink : Green;
        }
    }
}
