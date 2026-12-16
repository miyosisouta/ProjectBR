using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BomberRally.EditorTools
{
    /// <summary>
    /// 人数・難易度選択のシーン（タイトルの次の画面）を組み立て、関係するシーンを Build Settings に登録する。
    /// メニュー: BomberRally > 人数選択シーンを作成
    ///
    /// 画像（角丸パネル・爆弾アイコン・背景のストライプなど）はここで描いて Assets/UI/GameSetup/ に PNG で保存する。
    /// 日本語フォントは TextMesh Pro/Fonts/GenEiKiwamiGo.ttf から動的フォントアセットを作る
    /// （既存の GenEiKiwamiGo SDF.asset は git 管理外で、人によって無いため使わない）。
    /// </summary>
    public static class GameSetupSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/GameSetupScene.unity";
        private const string SpriteFolder = "Assets/UI/GameSetup";
        private const string FontFolder = "Assets/UI/Fonts";
        private const string SourceFontPath = "Assets/TextMesh Pro/Fonts/GenEiKiwamiGo.ttf";
        private const string FontAssetPath = FontFolder + "/GenEiKiwamiGo Dynamic SDF.asset";
        private const string OutlineMaterialPath = FontFolder + "/GenEiKiwamiGo Dynamic SDF - Outline.mat";

        /// <summary>タイトル → 人数選択 → ラリー の順で Build Settings に並べたいシーン</summary>
        private static readonly string[] FlowScenes =
        {
            "Assets/Scenes/TitleScene.unity",
            ScenePath,
            "Assets/Scenes/RallyPrototype.unity",
        };

        private static readonly Color Ink = new Color(0.16f, 0.14f, 0.32f);
        private static readonly Color Sky = new Color(0.45f, 0.8f, 1f);
        private static readonly Color PanelColor = new Color(1f, 1f, 1f, 0.94f);
        private static readonly Color Accent = new Color(1f, 0.55f, 0.12f);
        private static readonly Color RibbonColor = new Color(1f, 0.35f, 0.55f);

        // 4 人分のカード・4 段階のチップを並べる X 座標（パネルの中心から）
        private static readonly float[] ColumnX = { -260f, 40f, 340f, 640f };

        private static TMP_FontAsset font;
        private static Material outlineMaterial;
        private static readonly StringBuilder usedCharacters = new StringBuilder();

        private class Sprites
        {
            public Sprite Rounded;
            public Sprite Frame;
            public Sprite Triangle;
            public Sprite Bomb;
            public Sprite Glow;
            public Sprite Gradient;
            public Texture2D Stripes;
        }

        [MenuItem("BomberRally/人数選択シーンを作成")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(ScenePath) &&
                !EditorUtility.DisplayDialog("確認", $"{ScenePath} を作り直しますか？", "作り直す", "やめる"))
            {
                return;
            }

            usedCharacters.Clear();
            font = LoadOrCreateFont();
            if (font == null) return;
            outlineMaterial = LoadOrCreateOutlineMaterial(font);
            var sprites = CreateSprites();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var cam = Camera.main;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var root = (RectTransform)canvasGo.transform;

            var menu = new GameObject("GameSetupMenu").AddComponent<GameSetupMenu>();
            var so = new SerializedObject(menu);

            var stripes = BuildBackground(root, sprites);
            BuildHeader(root, sprites);
            BuildPlayersRow(root, sprites, so);
            BuildDifficultyRow(root, sprites, so);
            BuildStartRow(root, sprites, so);
            BuildHint(root);

            var cursor = CreateImage(root, "Cursor", sprites.Triangle, new Vector2(0f, 0f), new Vector2(54f, 54f), RibbonColor);
            AddShadow(cursor.gameObject, 6f);

            so.FindProperty("cursor").objectReferenceValue = cursor.rectTransform;
            so.FindProperty("stripes").objectReferenceValue = stripes;
            so.ApplyModifiedPropertiesWithoutUndo();

            // 実行中に動的に字を足すとフォントアセットが書き換わって差分が出るので、使う字は先に入れておく
            usedCharacters.Append(GameSetupMenu.CollectDisplayCharacters(menu));
            string chars = new string(usedCharacters.ToString().Distinct().ToArray());
            if (!font.TryAddCharacters(chars, out string missing) && !string.IsNullOrEmpty(missing))
            {
                Debug.LogWarning($"フォントに無い字があります: {missing}");
            }
            EditorUtility.SetDirty(font);
            AssetDatabase.SaveAssets();

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterBuildScenes();
            Debug.Log($"{ScenePath} を作成し、Build Settings にシーンを登録しました");
        }

        // ==================================================
        // 画面の各部
        // ==================================================

        private static RawImage BuildBackground(RectTransform root, Sprites sprites)
        {
            var bg = CreateImage(root, "Background", sprites.Gradient, Vector2.zero, Vector2.zero, Color.white);
            Stretch(bg.rectTransform);

            var stripesGo = new GameObject("Stripes", typeof(RectTransform), typeof(RawImage));
            stripesGo.transform.SetParent(root, false);
            var stripes = stripesGo.GetComponent<RawImage>();
            stripes.texture = sprites.Stripes;
            stripes.color = new Color(1f, 1f, 1f, 0.14f);
            stripes.uvRect = new Rect(0f, 0f, 1920f / 128f, 1080f / 128f);
            stripes.raycastTarget = false;
            Stretch(stripes.rectTransform);

            // 大きな爆弾のシルエットを隅に置いて、何のゲームか一目で分かるようにする
            var bigBomb = CreateImage(root, "BigBomb", sprites.Bomb, new Vector2(760f, -330f), new Vector2(620f, 620f), new Color(1f, 1f, 1f, 0.12f));
            bigBomb.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 18f);
            var smallBomb = CreateImage(root, "SmallBomb", sprites.Bomb, new Vector2(-820f, 380f), new Vector2(300f, 300f), new Color(1f, 1f, 1f, 0.1f));
            smallBomb.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -24f);

            return stripes;
        }

        private static void BuildHeader(RectTransform root, Sprites sprites)
        {
            var ribbon = CreateImage(root, "TitleRibbon", sprites.Rounded, new Vector2(0f, 445f), new Vector2(940f, 120f), RibbonColor);
            ribbon.type = Image.Type.Sliced;
            ribbon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -2f);
            AddShadow(ribbon.gameObject, 10f);
            var title = CreateText(ribbon.rectTransform, "Title", "あそびかたを決めよう！", Vector2.zero, new Vector2(900f, 120f), 70f, true);
            title.characterSpacing = 4f;
        }

        private static void BuildPlayersRow(RectTransform root, Sprites sprites, SerializedObject so)
        {
            var panel = CreatePanel(root, "PlayersRow", sprites, new Vector2(0f, 190f), new Vector2(1640f, 280f), out var frame);
            SetRow(so, 0, panel, frame);

            SectionLabel(CreateText(panel, "Label", "遊ぶ人数", new Vector2(-640f, 62f), new Vector2(340f, 80f), 52f, false));

            var count = CreateText(panel, "Count", "1人", new Vector2(-640f, -40f), new Vector2(220f, 140f), 110f, true);
            var left = CreateImage(panel, "ArrowLeft", sprites.Triangle, new Vector2(-750f, -40f), new Vector2(50f, 50f), Accent);
            left.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);
            var right = CreateImage(panel, "ArrowRight", sprites.Triangle, new Vector2(-530f, -40f), new Vector2(50f, 50f), Accent);
            so.FindProperty("playerCountText").objectReferenceValue = count;
            so.FindProperty("playerArrowLeft").objectReferenceValue = left;
            so.FindProperty("playerArrowRight").objectReferenceValue = right;

            var cards = so.FindProperty("cards");
            cards.arraySize = GameSetup.MaxPlayers;
            for (int i = 0; i < GameSetup.MaxPlayers; i++)
            {
                var cardRoot = CreateRect(panel, $"Card{i + 1}", new Vector2(ColumnX[i], 0f), new Vector2(270f, 220f));
                var card = CreateImage(cardRoot, "Card", sprites.Rounded, Vector2.zero, new Vector2(270f, 220f), new Color(0.85f, 0.87f, 0.92f));
                card.type = Image.Type.Sliced;
                AddShadow(card.gameObject, 8f);

                var badge = CreateText(card.rectTransform, "Badge", $"{i + 1}P", Vector2.zero, new Vector2(250f, 140f), 110f, true);

                var element = cards.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("root").objectReferenceValue = cardRoot;
                element.FindPropertyRelative("card").objectReferenceValue = card;
                element.FindPropertyRelative("badge").objectReferenceValue = badge;
            }
        }

        private static void BuildDifficultyRow(RectTransform root, Sprites sprites, SerializedObject so)
        {
            var panel = CreatePanel(root, "DifficultyRow", sprites, new Vector2(0f, -135f), new Vector2(1640f, 290f), out var frame);
            SetRow(so, 1, panel, frame);

            SectionLabel(CreateText(panel, "Label", "難易度", new Vector2(-640f, 28f), new Vector2(340f, 80f), 52f, false));

            var names = new[] { "かんたん", "ふつう", "むずかしい", "げきむず" };
            var chips = so.FindProperty("chips");
            chips.arraySize = names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                var chipRoot = CreateRect(panel, $"Chip{i + 1}", new Vector2(ColumnX[i], 28f), new Vector2(270f, 150f));
                var chip = CreateImage(chipRoot, "Chip", sprites.Rounded, Vector2.zero, new Vector2(270f, 150f), new Color(0.92f, 0.94f, 0.97f));
                chip.type = Image.Type.Sliced;
                AddShadow(chip.gameObject, 8f);
                var chipFrame = CreateImage(chipRoot, "Frame", sprites.Frame, Vector2.zero, new Vector2(290f, 170f), new Color(Ink.r, Ink.g, Ink.b, 0f));
                chipFrame.type = Image.Type.Sliced;

                var label = CreateText(chipRoot, "Label", names[i], new Vector2(0f, 26f), new Vector2(260f, 70f), 46f, true);

                // 爆弾の数で強さを表す（かんたん 1 個 〜 げきむず 4 個）
                var bombRow = CreateRect(chipRoot, "Bombs", new Vector2(0f, -36f), new Vector2(240f, 52f));
                var bombsProp = chips.GetArrayElementAtIndex(i).FindPropertyRelative("bombs");
                bombsProp.arraySize = i + 1;
                for (int b = 0; b <= i; b++)
                {
                    float x = (b - i * 0.5f) * 54f;
                    var bomb = CreateImage(bombRow, $"Bomb{b + 1}", sprites.Bomb, new Vector2(x, 0f), new Vector2(52f, 52f), Color.white);
                    bombsProp.GetArrayElementAtIndex(b).objectReferenceValue = bomb;
                }

                var element = chips.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("root").objectReferenceValue = chipRoot;
                element.FindPropertyRelative("chip").objectReferenceValue = chip;
                element.FindPropertyRelative("frame").objectReferenceValue = chipFrame;
                element.FindPropertyRelative("label").objectReferenceValue = label;
            }

            var description = CreateText(panel, "Description", "ほどよい手ごたえ", new Vector2(190f, -100f), new Vector2(1200f, 50f), 32f, false);
            description.color = Ink;
            so.FindProperty("difficultyDescription").objectReferenceValue = description;
        }

        private static void BuildStartRow(RectTransform root, Sprites sprites, SerializedObject so)
        {
            var row = CreateRect(root, "StartRow", new Vector2(0f, -385f), new Vector2(600f, 130f));
            row.gameObject.AddComponent<CanvasGroup>();
            SetRow(so, 2, row, null);

            var glow = CreateImage(row, "Glow", sprites.Glow, Vector2.zero, new Vector2(1000f, 340f), new Color(1f, 0.72f, 0.15f, 0.4f));
            var buttonRoot = CreateRect(row, "Button", Vector2.zero, new Vector2(560f, 120f));
            var button = CreateImage(buttonRoot, "Body", sprites.Rounded, Vector2.zero, new Vector2(560f, 120f), new Color(1f, 0.72f, 0.15f));
            button.type = Image.Type.Sliced;
            button.pixelsPerUnitMultiplier = 0.7f;
            AddShadow(button.gameObject, 10f);
            var label = CreateText(buttonRoot, "Label", "スタート！", Vector2.zero, new Vector2(540f, 120f), 66f, true);
            label.characterSpacing = 6f;

            so.FindProperty("startButton").objectReferenceValue = buttonRoot;
            so.FindProperty("startButtonImage").objectReferenceValue = button;
            so.FindProperty("startGlow").objectReferenceValue = glow;
        }

        private static void BuildHint(RectTransform root)
        {
            const string key = "<mark=#FFFFFFB0 padding=\"14,14,6,6\">";
            var hint = CreateText(root, "Hint",
                $"{key}Ａ</mark>　けってい　　　{key}Ｂ</mark>　もどる",
                new Vector2(0f, -505f), new Vector2(1800f, 50f), 28f, false);
            hint.color = Ink;
            hint.alpha = 0.8f;
        }

        // ==================================================
        // 部品づくり
        // ==================================================

        private static RectTransform CreatePanel(RectTransform parent, string name, Sprites sprites, Vector2 position, Vector2 size, out Image frame)
        {
            var panel = CreateImage(parent, name, sprites.Rounded, position, size, PanelColor);
            panel.type = Image.Type.Sliced;
            panel.gameObject.AddComponent<CanvasGroup>();
            AddShadow(panel.gameObject, 14f);

            frame = CreateImage(panel.rectTransform, "SelectFrame", sprites.Frame, Vector2.zero, size + new Vector2(24f, 24f), new Color(Accent.r, Accent.g, Accent.b, 0f));
            frame.type = Image.Type.Sliced;
            return panel.rectTransform;
        }

        private static void SetRow(SerializedObject so, int index, RectTransform root, Image frame)
        {
            var rows = so.FindProperty("rows");
            if (rows.arraySize <= index) rows.arraySize = index + 1;
            var element = rows.GetArrayElementAtIndex(index);
            element.FindPropertyRelative("root").objectReferenceValue = root;
            element.FindPropertyRelative("group").objectReferenceValue = root.GetComponent<CanvasGroup>();
            element.FindPropertyRelative("frame").objectReferenceValue = frame;
        }

        private static RectTransform CreateRect(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Image CreateImage(Transform parent, string name, Sprite sprite, Vector2 position, Vector2 size, Color color)
        {
            var rect = CreateRect(parent, name, position, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text CreateText(Transform parent, string name, string text, Vector2 position, Vector2 size, float fontSize, bool outlined)
        {
            var rect = CreateRect(parent, name, position, size);
            var tmp = rect.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.font = font;
            if (outlined && outlineMaterial != null) tmp.fontSharedMaterial = outlineMaterial;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.raycastTarget = false;
            usedCharacters.Append(text);
            return tmp;
        }

        /// <summary>白いパネルの上の見出し。縁取りなしの濃い色の太字にする。</summary>
        private static void SectionLabel(TMP_Text text)
        {
            text.color = Ink;
            text.fontStyle = FontStyles.Bold;
        }

        private static void AddShadow(GameObject go, float distance)
        {
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0.1f, 0.2f, 0.45f, 0.22f);
            shadow.effectDistance = new Vector2(0f, -distance);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        // ==================================================
        // フォント
        // ==================================================

        private static TMP_FontAsset LoadOrCreateFont()
        {
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if (existing != null) return existing;

            var source = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
            if (source == null)
            {
                EditorUtility.DisplayDialog("エラー", $"{SourceFontPath} が見つかりません。", "OK");
                return null;
            }

            EnsureFolder(FontFolder);
            var asset = TMP_FontAsset.CreateFontAsset(source, 72, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            asset.name = Path.GetFileNameWithoutExtension(FontAssetPath);
            AssetDatabase.CreateAsset(asset, FontAssetPath);

            // アトラスとマテリアルはフォントアセットの中に入れておかないと保存されない
            asset.atlasTextures[0].name = asset.name + " Atlas";
            AssetDatabase.AddObjectToAsset(asset.atlasTextures[0], asset);
            asset.material.name = asset.name + " Material";
            AssetDatabase.AddObjectToAsset(asset.material, asset);
            AssetDatabase.SaveAssets();
            return asset;
        }

        /// <summary>見出し用：濃い縁取り＋下に落ちる影。</summary>
        private static Material LoadOrCreateOutlineMaterial(TMP_FontAsset fontAsset)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(OutlineMaterialPath);
            if (mat == null)
            {
                mat = new Material(fontAsset.material);
                AssetDatabase.CreateAsset(mat, OutlineMaterialPath);
            }
            mat.SetTexture("_MainTex", fontAsset.material.GetTexture("_MainTex"));
            mat.EnableKeyword("OUTLINE_ON");
            mat.SetFloat("_OutlineWidth", 0.22f);
            mat.SetColor("_OutlineColor", Ink);
            mat.SetFloat("_FaceDilate", 0.1f);
            mat.EnableKeyword("UNDERLAY_ON");
            mat.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.55f));
            mat.SetFloat("_UnderlayOffsetX", 0f);
            mat.SetFloat("_UnderlayOffsetY", -0.9f);
            mat.SetFloat("_UnderlayDilate", 0.3f);
            mat.SetFloat("_UnderlaySoftness", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ==================================================
        // 画像（ここで描いて PNG にする）
        // ==================================================

        private static Sprites CreateSprites()
        {
            EnsureFolder(SpriteFolder);
            var s = new Sprites
            {
                Rounded = SaveSprite("Rounded", 128, 128, (x, y) => White(RoundedAlpha(x, y, 128, 128, 40f)), 44),
                Frame = SaveSprite("RoundedFrame", 128, 128, (x, y) =>
                {
                    float d = RoundedDistance(x, y, 128, 128, 40f);
                    return White(Mathf.Clamp01(0.5f - (Mathf.Abs(d + 4f) - 4f)));
                }, 44),
                Triangle = SaveSprite("Triangle", 64, 64, (x, y) => White(Supersample(x, y, InTriangle)), 0),
                Bomb = SaveSprite("Bomb", 128, 128, DrawBomb, 0),
                Glow = SaveSprite("Glow", 128, 128, (x, y) =>
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(64f, 64f)) / 64f;
                    float a = Mathf.Clamp01(1f - d);
                    return White(a * a);
                }, 0),
                Gradient = SaveSprite("BackgroundGradient", 4, 256, (x, y) =>
                    Color.Lerp(new Color(0.62f, 0.9f, 1f), new Color(0.3f, 0.72f, 1f), y / 255f), 0),
            };

            // ストライプは RawImage でくり返し並べるので、スプライトではなく普通のテクスチャにする
            string stripesPath = SavePng("Stripes", 128, 128, (x, y) =>
            {
                float v = Mathf.Repeat((x + y) / 64f, 1f);
                return White(Mathf.Clamp01((0.5f - Mathf.Abs(v - 0.5f) - 0.25f) * 64f + 0.5f));
            });
            var importer = (TextureImporter)AssetImporter.GetAtPath(stripesPath);
            importer.textureType = TextureImporterType.Default;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
            s.Stripes = AssetDatabase.LoadAssetAtPath<Texture2D>(stripesPath);
            return s;
        }

        private static Color White(float alpha) => new Color(1f, 1f, 1f, alpha);

        private static float RoundedDistance(int x, int y, int w, int h, float radius)
        {
            var p = new Vector2(x + 0.5f - w * 0.5f, y + 0.5f - h * 0.5f);
            var q = new Vector2(Mathf.Abs(p.x) - (w * 0.5f - radius), Mathf.Abs(p.y) - (h * 0.5f - radius));
            float outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        private static float RoundedAlpha(int x, int y, int w, int h, float radius) => Mathf.Clamp01(0.5f - RoundedDistance(x, y, w, h, radius));

        private static bool InTriangle(float x, float y)
        {
            // 右向きの三角（64px 四方の中に少し余白を取る）
            var a = new Vector2(10f, 6f);
            var b = new Vector2(10f, 58f);
            var c = new Vector2(58f, 32f);
            float Cross(Vector2 p1, Vector2 p2, Vector2 p) => (p2.x - p1.x) * (p.y - p1.y) - (p2.y - p1.y) * (p.x - p1.x);
            var pt = new Vector2(x, y);
            float d1 = Cross(a, b, pt), d2 = Cross(b, c, pt), d3 = Cross(c, a, pt);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0;
            bool pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        private static float Supersample(int x, int y, Func<float, float, bool> inside)
        {
            int hits = 0;
            for (int sy = 0; sy < 4; sy++)
            for (int sx = 0; sx < 4; sx++)
            {
                if (inside(x + (sx + 0.5f) / 4f, y + (sy + 0.5f) / 4f)) hits++;
            }
            return hits / 16f;
        }

        /// <summary>丸い爆弾：本体・ハイライト・口金・導火線・火花。</summary>
        private static Color DrawBomb(int x, int y)
        {
            var result = new Color(0f, 0f, 0f, 0f);
            for (int sy = 0; sy < 4; sy++)
            for (int sx = 0; sx < 4; sx++)
            {
                var p = new Vector2(x + (sx + 0.5f) / 4f, y + (sy + 0.5f) / 4f);
                result += BombSample(p) / 16f;
            }
            return result;
        }

        private static Color BombSample(Vector2 p)
        {
            var body = new Vector2(56f, 52f);
            var spark = new Vector2(104f, 108f);
            var sparkDir = p - spark;
            float angle = Mathf.Atan2(sparkDir.y, sparkDir.x);
            float starRadius = 13f + 7f * Mathf.Cos(angle * 6f);

            if (sparkDir.magnitude < starRadius * 0.45f) return new Color(1f, 0.97f, 0.7f, 1f);
            if (sparkDir.magnitude < starRadius) return new Color(1f, 0.72f, 0.15f, 1f);

            // 導火線：口金から火花へ少し曲がった線
            for (float t = 0f; t <= 1f; t += 0.05f)
            {
                var point = Vector2.Lerp(new Vector2(86f, 86f), spark, t) + new Vector2(-6f, 6f) * Mathf.Sin(t * Mathf.PI);
                if (Vector2.Distance(p, point) < 3.2f) return new Color(0.85f, 0.68f, 0.45f, 1f);
            }

            if (Vector2.Distance(p, new Vector2(83f, 80f)) < 12f) return new Color(0.42f, 0.4f, 0.55f, 1f);

            float d = Vector2.Distance(p, body);
            if (d < 42f)
            {
                if (Vector2.Distance(p, new Vector2(42f, 68f)) < 10f) return new Color(0.75f, 0.74f, 0.88f, 1f);
                // 縁を少し濃くして立体感を出す
                return Color.Lerp(new Color(0.24f, 0.22f, 0.34f), new Color(0.14f, 0.12f, 0.2f), Mathf.InverseLerp(30f, 42f, d));
            }
            return new Color(0f, 0f, 0f, 0f);
        }

        private static Sprite SaveSprite(string name, int width, int height, Func<int, int, Color> pixel, int border)
        {
            string path = SavePng(name, width, height, pixel);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = new Vector4(border, border, border, border);
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static string SavePng(string name, int width, int height, Func<int, int, Color> pixel)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                pixels[y * width + x] = pixel(x, y);
            }
            tex.SetPixels(pixels);
            tex.Apply();

            string path = $"{SpriteFolder}/{name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>流れに必要なシーンを、既存の並びを崩さずに足りない分だけ追加する。</summary>
        private static void RegisterBuildScenes()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            foreach (var path in FlowScenes)
            {
                if (!File.Exists(path))
                {
                    Debug.LogWarning($"{path} が見つからないため Build Settings に登録しませんでした");
                    continue;
                }
                if (scenes.Any(s => s.path == path)) continue;
                scenes.Add(new EditorBuildSettingsScene(path, true));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
