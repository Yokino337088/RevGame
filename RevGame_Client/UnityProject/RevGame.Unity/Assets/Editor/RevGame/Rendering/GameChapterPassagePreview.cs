using System;
using System.Collections.Generic;
using System.IO;
using RevGame.Core;
using RevGame.UI;
using RevGame.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RevGame.Editor
{
    /// <summary>在隔离的编辑态场景中布置远征棋盘，调用与战斗相同的相机合成。只预览美术，不推进玩法。</summary>
    public static class GameChapterPassagePreview
    {
        /// <summary>远征横屏的标准宽度，单位像素。</summary>
        private const int Width = 1920;
        /// <summary>远征横屏的标准高度，单位像素。</summary>
        private const int Height = 1080;
        /// <summary>六章正式素材名。首章原画取打入图集前的源图。</summary>
        private static readonly string[] Chapters =
        {
            "Chapter01_Tutorial", "Chapter02_Village", "Chapter03_Lake", "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Temple"
        };

        /// <summary>按固定帧号输出 PNG，便于同一时刻改色和调节飞行幅度。任何异常均归还相机、网格和读回缓冲。</summary>
        public static string Capture(int chapter, int first, int count)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || chapter < 1 || chapter >= Chapters.Length ||
                first < 0 || first > 90 || count < 1 || count > 91 - first)
            {
                throw new ArgumentException("预览要求编辑态，起始章节 1～5，帧号 0～90，至少输出一张");
            }
            string folder = Path.GetFullPath("../../../.codex/work/expedition-passage/motion/" + chapter + "-to-" + (chapter + 1));
            Directory.CreateDirectory(folder);
            var temporary = new List<Object>();
            Scene scene = EditorSceneManager.NewPreviewScene();
            RenderTexture previous = RenderTexture.active;
            RenderTexture output = null;
            try
            {
                Vector2 size = new Vector2(Width, Height);
                Rect board = GameBattleLayout.Calculate(size, new Rect(0, 0, 1, 1)).Board;
                var rect = new Rect(board.x / Width, board.y / Height, board.width / Width, board.height / Height);
                var camera = AddObject<Camera>(scene, "章节预览相机");
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = Consts.BoardSize * Consts.CellSize * .5f / rect.height;
                camera.transform.position = new Vector3(0, (.5f - rect.center.y) * 2 * camera.orthographicSize, -10);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.allowMSAA = false;
                output = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = output;
                var readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                temporary.Add(readback);
                var background = AddObject<SpriteRenderer>(scene, "章节原画");
                var cells = BuildCells(scene);
                Material paint = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameRes/Material/Board/ChapterPassage.mat");
                // 五段首尾按同一时间线取景，上一段最后的波纹会接到下一段的开头。
                float start = 2 + (chapter - 1) * 3;
                BindChapter(chapter, background, cells, camera, rect, temporary);
                using var passage = new ChapterPassage(camera, paint, chapter + 1, rect, background, cells, chapter);
                BindChapter(chapter + 1, background, cells, camera, rect, temporary);
                for (int i = first; i < first + count; i++)
                {
                    // 所有对象沿同一显示时钟采样，重跑某一帧时不受此前预览帧数影响。
                    float time = i / 30f;
                    passage.SetProgress(time / ChapterPassage.Duration);
                    passage.SetSceneryPreviewTime(start + time);
                    background.sharedMaterial.SetFloat("_PreviewTime", start + time);
                    cells[0].sharedMaterial.SetFloat("_PreviewTime", start + time);
                    camera.Render();
                    RenderTexture.active = output;
                    readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                    File.WriteAllBytes(Path.Combine(folder, i.ToString("D3") + ".png"), readback.EncodeToPNG());
                }
                return $"第 {chapter} 章至第 {chapter + 1} 章，{count} 帧，{Width}×{Height}，{folder}";
            }
            finally
            {
                RenderTexture.active = previous;
                EditorSceneManager.ClosePreviewScene(scene);
                foreach (Object item in temporary)
                {
                    Object.DestroyImmediate(item);
                }
                if (output != null)
                {
                    RenderTexture.ReleaseTemporary(output);
                }
            }
        }

        /// <summary>相机和背景只归属预览场景，关闭预览时一起销毁。</summary>
        private static T AddObject<T>(Scene scene, string name) where T : Component
        {
            var node = new GameObject(name);
            SceneManager.MoveGameObjectToScene(node, scene);
            return node.AddComponent<T>();
        }

        /// <summary>沿用棋格的九宫格切片、间距和五个星位，隐藏与演出无关的操作提示。</summary>
        private static SpriteRenderer[] BuildCells(Scene scene)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameRes/Board/Tile/BoardCell.prefab");
            var cells = new SpriteRenderer[Consts.BoardSize * Consts.BoardSize];
            for (int i = 0; i < cells.Length; i++)
            {
                int x = i % Consts.BoardSize;
                int y = i / Consts.BoardSize;
                var cell = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                cell.transform.position = new BoardPos(x, y).ToWorldPosition(Consts.CellSize, Consts.BoardOriginOffset);
                cell.transform.Find("星位").gameObject.SetActive((x == 4 && y == 4) || (x == 2 || x == 6) && (y == 2 || y == 6));
                cells[i] = cell.GetComponent<SpriteRenderer>();
            }
            return cells;
        }

        /// <summary>按场景的等比铺满公式装配背景，切章时复用已有格子，只替换材质副本。</summary>
        private static void BindChapter(int chapter, SpriteRenderer background, SpriteRenderer[] cells, Camera camera,
            Rect board, List<Object> temporary)
        {
            string name = Chapters[chapter - 1];
            string art = chapter == 1 ? ChapterBackgroundMotionBake.TutorialArtwork : name;
            string materialName = chapter == 1 ? "ArcaneScene" : name + "_Material";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/GameRes/ChapterBackground/{art}.png");
            var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
            temporary.Add(sprite);
            var landscape = new Material(AssetDatabase.LoadAssetAtPath<Material>($"Assets/GameRes/Material/Background/{materialName}.mat"));
            temporary.Add(landscape);
            landscape.SetTexture("_ChapterTex", texture);
            landscape.SetVector("_BoardRect", new Vector4(board.x, board.y, board.width, board.height));
            landscape.SetFloat("_PreviewTime", 2);
            background.sprite = sprite;
            background.sharedMaterial = landscape;
            background.sortingOrder = -200;
            float height = camera.orthographicSize * 2;
            background.transform.localScale = Vector3.one * Mathf.Max(height / sprite.bounds.size.y, height * camera.aspect / sprite.bounds.size.x) * 1.02f;
            background.transform.position = new Vector3(0, camera.transform.position.y, 5);
            var tile = new Material(AssetDatabase.LoadAssetAtPath<Material>($"Assets/GameRes/Material/Board/{name}_Surface.mat"));
            temporary.Add(tile);
            tile.SetFloat("_PreviewTime", 2);
            if (chapter == 4)
            {
                tile.SetFloat("_MudStrength", 0);
                tile.SetFloat("_EddyDensity", 0);
                tile.SetFloat("_BubbleDensity", 0);
                tile.EnableKeyword("REVGAME_SWAMP_BOARD_BASE");
            }
            foreach (var cell in cells)
            {
                cell.sharedMaterial = tile;
            }
        }
    }
}
