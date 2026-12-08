using System;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>一份章节背景的资源租约，由战斗场景或独立剧情面板持有。第一章走图集，其余章走原画纹理。</summary>
    internal sealed class ChapterBackgroundLease : IDisposable
    {
        /// <summary>第四章水流网格的横向分段。只为平滑流场细分，泥纹和原画仍逐像素计算。</summary>
        private const int SwampFlowColumns = 32;
        /// <summary>和横向 32 段配合，使 16:9 原画上的纵向采样密度足以跟住回旋。</summary>
        private const int SwampFlowRows = 24;
        /// <summary>世界渲染器的顶点水流属性。旧材质没有此属性，仍使用普通四角 Sprite。</summary>
        internal static readonly int SwampVertexFlowId = Shader.PropertyToID("_SwampVertexFlow");
        /// <summary>湖面与沼泽交叉混合两份原画时的 UV 位移幅度。</summary>
        internal static readonly int FlowDistanceId = RevShader.Id("_FlowDistance");
        /// <summary>冰面第二份原画的混合权重。零会跳过冰下双影取样。</summary>
        internal static readonly int IceUnderlayId = RevShader.Id("_IceUnderlay");

        /// <summary>保存材质名称，供场景表现读取。</summary>
        private readonly string _materialName;
        /// <summary>保存着色器名称，供场景表现读取。</summary>
        private readonly string _shaderName;
        /// <summary>背景原画纹理的具名引用。第一章用图集时为空。</summary>
        private RevResLease _textureLease;
        /// <summary>背景材质的具名引用，在实际渲染者退出后归还。</summary>
        private RevResLease _materialLease;
        /// <summary>保存图集，供场景表现读取。</summary>
        private GameSpriteAtlasService.TutorialSpriteLease _atlas;
        /// <summary>跟踪场景表现的教学待处理是否成立。</summary>
        private bool _tutorialPending;
        /// <summary>保存教学错误，供场景表现读取。</summary>
        private Exception _tutorialError;
        /// <summary>跟踪场景表现的已释放是否成立。</summary>
        private bool _released;

        /// <summary>背景的逻辑图片名；第一章也是图集内 Sprite 名。</summary>
        public string Name
        {
            get;
        }
        /// <summary>读取当前贴图，由所属对象在状态变化时更新。</summary>
        public Texture2D Texture
        {
            get;
            private set;
        }
        /// <summary>读取当前精灵图，由所属对象在状态变化时更新。</summary>
        public Sprite Sprite
        {
            get;
            private set;
        }
        /// <summary>读取当前材质，由所属对象在状态变化时更新。</summary>
        public Material Material
        {
            get;
            private set;
        }
        /// <summary>本租约的世界 Sprite 已有供第四章顶点流场插值使用的细分网格。</summary>
        public bool HasSwampFlowGrid
        {
            get;
            private set;
        }

        /// <summary>用给定的章节、样式建立章节背景租约的初始状态。</summary>
        public ChapterBackgroundLease(int chapter, GamePresentation.ChapterBackgroundStyle style)
        {
            if (style == null || string.IsNullOrWhiteSpace(style.textureName) || string.IsNullOrWhiteSpace(style.materialName) || string.IsNullOrWhiteSpace(style.shaderName))
            {
                throw new InvalidOperationException("章节背景的图片与材质逻辑名不能为空：" + chapter);
            }
            Name = style.textureName;
            _materialName = style.materialName;
            _shaderName = style.shaderName;
        }

        /// <summary>找普通网页需要置零的二次取样参数。世界背景与剧情副本共用规则，旧材质和其他平台保留原参数。</summary>
        internal static int? WebSecondSampleProperty(int chapter, Material material)
        {
            if (GameBattleDevicePolicy.Current.Platform != GameBattlePlatform.Web)
            {
                return null;
            }
            int? property = chapter switch
            {
                3 or 4 => FlowDistanceId,
                5 => IceUnderlayId,
                _ => null
            };
            return property.HasValue && material.HasProperty(property.Value) ? property : null;
        }

        /// <summary>登记本次等待的首屏资源并取得引用。调用方先保存此对象，再等待以支持中途退出。</summary>
        public async RevTask LoadAsync(int chapter, string holder = nameof(ChapterBackgroundLease), RevSceneHandoffResources trace = null)
        {
            trace?.Require(RevResPath.Material_Background, _materialName, holder, blocksFirstFrame: true);
            _materialLease = RevResManager.LoadOwnedAsync(RevResPath.Material_Background, _materialName, typeof(Material), holder,
                group: RevResGroup.Scene);
            if (chapter == 1)
            {
                trace?.Require(RevResPath.Atlases, GameSpriteAtlasService.TutorialAtlasName, holder, blocksFirstFrame: true);
                _atlas = RevServices.GetRequired<GameSpriteAtlasService>().AcquireTutorialSprite();
                _tutorialPending = true;
                LoadTutorialSpriteAsync().Forget();
            }
            else
            {
                trace?.Require(GamePresentation.ChapterBackgroundRoot, Name, holder, blocksFirstFrame: true);
                _textureLease = RevResManager.LoadOwnedAsync(GamePresentation.ChapterBackgroundRoot, Name, typeof(Texture2D), holder,
                    group: RevResGroup.Scene);
            }

            // 加载预算使用现实时间。暂停战斗也要能报告超时，退出后的旧续体则直接返回。
            RevResHandle materialHandle = _materialLease.Handle;
            RevResHandle textureHandle = _textureLease?.Handle;
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!_released && (materialHandle.IsLoading || textureHandle?.IsLoading == true || _tutorialPending))
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    throw new TimeoutException("章节背景加载超时：" + chapter);
                }
                await RevTask.Yield();
            }
            if (_released)
            {
                return;
            }
            if (_tutorialError != null || (chapter == 1 && Sprite == null))
            {
                throw new InvalidOperationException("第一章图集加载失败：" + Name, _tutorialError);
            }

            if (textureHandle != null)
            {
                Texture = textureHandle.Content as Texture2D;
                if (!textureHandle.IsLoaded || Texture == null)
                {
                    throw new InvalidOperationException("背景图片加载失败：" + Name + " / " + textureHandle.ErrorReason);
                }
            }
            Material = materialHandle.Content as Material;
            if (!materialHandle.IsLoaded || Material == null)
            {
                throw new InvalidOperationException("章节独立材质加载失败：" + _materialName + " / " + materialHandle.ErrorReason);
            }
            if (Material.shader == null || !Material.shader.isSupported || Material.shader.name != _shaderName)
            {
                throw new InvalidOperationException("章节独立 Shader 未就绪、与材质不匹配或不支持当前平台：" + _materialName);
            }
        }

        /// <summary>加载教学精灵图。</summary>
        private async RevTask LoadTutorialSpriteAsync()
        {
            try
            {
                Sprite sprite = await _atlas.LoadAsync(Name);
                if (_released)
                {
                    if (sprite != null)
                    {
                        UnityEngine.Object.Destroy(sprite);
                    }
                    return;
                }
                Sprite = sprite;
            }
            catch (Exception error)
            {
                _tutorialError = error;
            }
            finally
            {
                _tutorialPending = false;
            }
        }

        /// <summary>为战斗创建全矩形 Sprite。第四章只有在渲染器和包内 Shader 都支持时才细分。</summary>
        public Sprite GetRendererSprite(bool useSwampFlowGrid)
        {
            if (Sprite == null)
            {
                Sprite = UnityEngine.Sprite.Create(Texture, new Rect(0, 0, Texture.width, Texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                Sprite.name = Name;
                if (useSwampFlowGrid && Material.HasProperty(SwampVertexFlowId))
                {
                    ApplySwampFlowGrid(Sprite);
                    HasSwampFlowGrid = true;
                }
            }
            return Sprite;
        }

        /// <summary>构建带完整原画 UV 的四章水流网格。Unity 接管几何，当前章节 Sprite 退场时一并释放。</summary>
        private static void ApplySwampFlowGrid(Sprite sprite)
        {
            int stride = SwampFlowColumns + 1;
            var vertices = new Vector2[stride * (SwampFlowRows + 1)];
            var indices = new ushort[SwampFlowColumns * SwampFlowRows * 6];
            Vector2 step = new Vector2(sprite.rect.width / SwampFlowColumns, sprite.rect.height / SwampFlowRows);
            // OverrideGeometry 读取 Sprite 矩形内的像素坐标，并从坐标还原 UV。四边仍覆盖整张原画。
            for (int row = 0; row <= SwampFlowRows; row++)
            {
                for (int column = 0; column <= SwampFlowColumns; column++)
                {
                    vertices[row * stride + column] = new Vector2(column * step.x, row * step.y);
                }
            }

            // 每个小矩形共享四个角。统一对角线并保留原矩形绕序，边界的水流连续插值。
            int index = 0;
            for (int row = 0; row < SwampFlowRows; row++)
            {
                for (int column = 0; column < SwampFlowColumns; column++)
                {
                    int bottomLeft = row * stride + column;
                    indices[index++] = (ushort)bottomLeft;
                    indices[index++] = (ushort)(bottomLeft + stride);
                    indices[index++] = (ushort)(bottomLeft + 1);
                    indices[index++] = (ushort)(bottomLeft + 1);
                    indices[index++] = (ushort)(bottomLeft + stride);
                    indices[index++] = (ushort)(bottomLeft + stride + 1);
                }
            }
            sprite.OverrideGeometry(vertices, indices);
        }

        /// <summary>幂等归还。调用方先清除可见对象引用，取消后晚到的图集 Sprite 由原请求销毁。</summary>
        public void Dispose()
        {
            if (_released)
            {
                return;
            }
            _released = true;
            if (Sprite != null)
            {
                UnityEngine.Object.Destroy(Sprite);
            }
            Sprite = null;
            HasSwampFlowGrid = false;
            Texture = null;
            Material = null;
            _textureLease?.Dispose();
            _textureLease = null;
            _materialLease?.Dispose();
            _materialLease = null;
            _atlas?.Dispose();
            _atlas = null;
        }
    }
}
