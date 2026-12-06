#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>棋盘格面开发诊断。停绘只作用于已登记的格面，其他显示和规则由当前战斗继续维护。</summary>
    public sealed partial class BoardView
    {
        /// <summary>临时停绘已显示的格面，记录实际改动的 Renderer，供隔离测试在清理时逐个恢复。</summary>
        internal void SuppressSurfaceDraws(List<SpriteRenderer> suppressed)
        {
            foreach (BoardCellView cell in _cells)
            {
                SpriteRenderer surface = cell.SurfaceRenderer;
                if (surface != null && surface.enabled && surface.gameObject.activeInHierarchy && !surface.forceRenderingOff)
                {
                    surface.forceRenderingOff = true;
                    suppressed.Add(surface);
                }
            }
        }

        /// <summary>隔离实战在发布前后两种遮挡之间切换。未绑定深度或格面正在演出时拒绝。</summary>
        internal bool TrySetBackgroundOcclusionForDiagnostics(bool expanded)
        {
            if (_backgroundDepthCommand == null || _backgroundDepthCamera == null || _backgroundDepthLease == null
                || _released || StoryPresentationHidden || HasLiftedSurfaces || _backgroundDepthSuspended)
            {
                return false;
            }

            // 第一章历史基线没有预通道。复用当前网格，只切相机挂接，确保画面对照使用同一背景材质。
            if (SurfaceChapter == 1)
            {
                _backgroundDepthDiagnosticDisabled = !expanded;
                SetBackgroundDepthAttached(true);
                return BackgroundDepthAttached == expanded;
            }

            // 其余章节原先就有格芯遮挡。两个模式都保留同一次深度绘制。
            if (_backgroundDepthExpanded != expanded
                && !TryReplaceBackgroundDepthDraw(_backgroundDepthLease.Handle.Content as Material, expanded))
            {
                return false;
            }
            return _backgroundDepthExpanded == expanded && BackgroundDepthAttached;
        }

        /// <summary>记录参与对照的格面数、当前深度范围和合并网格顶点数，区分停绘颜色与重建遮挡。</summary>
        internal object SurfaceDrawSnapshot()
        {
            int surfaces = 0;
            int visibleSurfaces = 0;
            foreach (BoardCellView cell in _cells)
            {
                SpriteRenderer surface = cell.SurfaceRenderer;
                if (surface != null && surface.enabled && surface.gameObject.activeInHierarchy)
                {
                    surfaces++;
                    if (!surface.forceRenderingOff)
                    {
                        visibleSurfaces++;
                    }
                }
            }
            return new Dictionary<string, object>
            {
                ["chapter"] = SurfaceChapter,
                ["surfaces"] = surfaces,
                ["visibleSurfaces"] = visibleSurfaces,
                ["depthAttached"] = BackgroundDepthAttached,
                ["depthExpanded"] = _backgroundDepthExpanded,
                ["depthVertices"] = _backgroundDepthMesh == null ? 0 : _backgroundDepthMesh.vertexCount
            };
        }

        /// <summary>开发态核对格面材质与 Sprite 图集页是否一致，并读取第四章光斑、棋盘提示和资源引用。</summary>
        public object MagicSnapshot()
        {
            var materials = new HashSet<int>();
            var eyeStates = new List<object>();
            int highlights = 0, invalidHighlights = 0, missingHighlights = 0;
            int animatedCells = 0, renderers = 0;
            int sharedSurfaceTextureCells = 0;
            Texture sharedTexture = _surfaceMaterial == null ? null : _surfaceMaterial.GetTexture(SurfaceMainTexture);
            bool eyePacked = true, supported = true;
            var battle = RevServices.GetRequired<IBattleService>();
            var tutorial = RevLogic.Get<RevGame.Flow.TutorialLogic>();
            bool guided = tutorial != null && tutorial.Active;
            foreach (BoardCellView cell in _cells)
            {
                SpriteRenderer surface = cell.SurfaceRenderer;

                if (surface != null && surface.sharedMaterial != null)
                {
                    materials.Add(surface.sharedMaterial.GetInstanceID());
                    supported &= surface.sharedMaterial.shader.isSupported;

                    if (surface.sharedMaterial == _surfaceMaterial)
                    {
                        animatedCells++;
                        if (sharedTexture != null && surface.sprite != null && surface.sprite.texture == sharedTexture)
                        {
                            sharedSurfaceTextureCells++;
                        }
                    }
                }

                renderers += cell.GetComponentsInChildren<SpriteRenderer>(true).Length;
                bool expected = !guided && (battle.CanPlaySelectedAt(cell.Position) || (battle.SelectedPieceId != 0 && battle.Board.GetPiece(cell.Position)?.Id == battle.SelectedPieceId));

                if (cell.IsHighlighted)
                {
                    highlights++;

                    if (!expected)
                    {
                        invalidHighlights++;
                    }
                }

                else
                    if (expected)
                    {
                        missingHighlights++;
                    }
                if (cell.IsEyeVisible)
                {
                    SpriteRenderer eye = cell.transform.Find("眼").GetComponent<SpriteRenderer>();
                    eyePacked &= eye.sprite != null && eye.sprite.packed && cell.EyeFrameCount == 4;
                    eyeStates.Add(new Dictionary<string, object> { ["x"] = cell.Position.X, ["y"] = cell.Position.Y, ["frame"] = cell.EyeFrame, ["name"] = eye.sprite == null ? "" : eye.sprite.name });
                }
            }
            var refs = new List<int>();
            foreach (string name in SurfaceNames)
            {
                refs.Add(RevResManager.GetRefCount(SurfaceRoot, name + "_Surface"));
            }
            return new Dictionary<string, object>
            {
                ["chapter"] = SurfaceChapter,
                ["ready"] = _surfaceReady,
                ["cells"] = _cells.Count,
                ["shader"] = _surfaceMaterial == null ? "" : _surfaceMaterial.shader.name,
                ["supported"] = supported,
                ["materialCount"] = materials.Count,
                ["sharedSurfaceTextureCells"] = sharedSurfaceTextureCells,
                // 只读实际使用的第四章参数，供旧包与关闭环境光斑后的同场对照。
                ["swampAmbientGlow"] = SurfaceChapter == 4 && _surfaceMaterial != null ? (object)_surfaceMaterial.GetFloat(SwampMudHighlightStrength) : null,
                ["swampVisibleRim"] = SurfaceChapter == 4 && _surfaceMaterial != null
                    ? (object)(_surfaceMaterial.GetFloat("_RimStrength") * _surfaceMaterial.GetFloat("_Strength")) : null,
                ["swampEddyDensity"] = SurfaceChapter == 4 && _surfaceMaterial != null ? (object)_surfaceMaterial.GetFloat(SwampEddyDensity) : null,
                ["swampBubbleDensity"] = SurfaceChapter == 4 && _surfaceMaterial != null ? (object)_surfaceMaterial.GetFloat(SwampBubbleDensity) : null,
                ["swampBaseSurface"] = SurfaceChapter == 4 && _surfaceMaterial != null && _surfaceMaterial.IsKeywordEnabled(SwampBaseSurfaceKeyword),
                ["animatedCells"] = animatedCells,
                ["cellRenderers"] = renderers,
                ["highlights"] = highlights,
                ["invalidHighlights"] = invalidHighlights,
                ["missingHighlights"] = missingHighlights,
                ["placementShader"] = _cells.Count == 0 ? "" : _cells[0].PlacementRenderer.sharedMaterial.shader.name,
                ["eyeAnimationCells"] = _visibleEyeCells.Count,
                ["eyes"] = eyeStates,
                ["eyePacked"] = eyePacked,
                ["materialRefs"] = refs,
                ["error"] = LoadError ?? ""
            };
        }
    }
}
#endif
