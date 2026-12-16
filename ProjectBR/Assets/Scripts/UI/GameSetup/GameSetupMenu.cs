using System;
using System.Text;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BomberRally
{
    /// <summary>
    /// タイトルの次の画面。遊ぶ人数と難易度を選んでラリーのシーンへ進む。
    /// 上下で項目を選び、左右で値を変える。決定で次の項目へ、スタートで開始。戻るでタイトルへ。
    /// キーボードでも、どのゲームパッドからでも操作できる（UI の選択状態は使わず、入力を直接読む）。
    /// 見た目の部品は GameSetupSceneBuilder が作ってつなぐ。動き（登場・選択・ポンと弾む）はここで付ける。
    /// </summary>
    public class GameSetupMenu : MonoBehaviour
    {
        private enum Row
        {
            Players,
            Difficulty,
            Start,
        }

        private const int RowCount = 3;

        [Serializable]
        public class RowView
        {
            public RectTransform root;
            public CanvasGroup group;
            [Tooltip("選ばれているときに光る枠")]
            public Image frame;
        }

        [Serializable]
        public class PlayerCardView
        {
            public RectTransform root;
            public Image card;
            public TMP_Text badge;
        }

        [Serializable]
        public class DifficultyChipView
        {
            public RectTransform root;
            public Image chip;
            public Image frame;
            public TMP_Text label;
            public Image[] bombs;
        }

        private static readonly DifficultyLevel[] Levels = (DifficultyLevel[])Enum.GetValues(typeof(DifficultyLevel));

        public const string CpuLabel = "CPU";
        public const string PlayerCountSuffix = "人";

        [Header("遷移先")]
        [Tooltip("スタートで読み込むシーン名（Build Settings に追加されていること）")]
        [SerializeField] private string rallySceneName = "RallyPrototype";
        [Tooltip("戻るで読み込むシーン名。空なら戻れない")]
        [SerializeField] private string titleSceneName = "TitleScene";

        [Header("難易度の表示（DifficultyLevel の順）")]
        [SerializeField] private string[] difficultyNames = { "かんたん", "ふつう", "むずかしい", "げきむず" };
        [SerializeField] private string[] difficultyBlurbs =
        {
            "はじめての人におすすめ",
            "ほどよい手ごたえ",
            "ＣＰＵが本気を出してくる",
            "反射神経の限界に挑め！",
        };
        [SerializeField] private Color[] difficultyColors =
        {
            new Color(0.36f, 0.82f, 0.42f),
            new Color(0.25f, 0.65f, 1f),
            new Color(1f, 0.55f, 0.2f),
            new Color(0.95f, 0.25f, 0.35f),
        };

        [Header("部品")]
        [SerializeField] private RowView[] rows = new RowView[RowCount];
        [Tooltip("選んでいる行の左で揺れる矢印")]
        [SerializeField] private RectTransform cursor;
        [SerializeField] private TMP_Text playerCountText;
        [SerializeField] private Image playerArrowLeft;
        [SerializeField] private Image playerArrowRight;
        [SerializeField] private PlayerCardView[] cards = new PlayerCardView[GameSetup.MaxPlayers];
        [SerializeField] private DifficultyChipView[] chips = new DifficultyChipView[4];
        [SerializeField] private TMP_Text difficultyDescription;
        [SerializeField] private RectTransform startButton;
        [SerializeField] private Image startButtonImage;
        [SerializeField] private Image startGlow;
        [Tooltip("背景の斜めストライプ。ゆっくり流す")]
        [SerializeField] private RawImage stripes;

        [Header("色")]
        [SerializeField] private Color[] playerColors =
        {
            new Color(1f, 0.35f, 0.6f),
            new Color(0.3f, 0.6f, 1f),
            new Color(1f, 0.8f, 0.2f),
            new Color(0.35f, 0.85f, 0.4f),
        };
        [SerializeField] private Color cpuCardColor = new Color(0.82f, 0.85f, 0.9f);
        [SerializeField] private Color chipIdleColor = new Color(0.92f, 0.94f, 0.97f);
        [SerializeField] private Color startColor = new Color(1f, 0.72f, 0.15f);
        [SerializeField] private Color startIdleColor = new Color(0.98f, 0.82f, 0.55f);

        [Header("入力")]
        [Tooltip("スティックをこれ以上倒したら 1 回分の入力とみなす")]
        [Range(0.1f, 1f)] [SerializeField] private float stickThreshold = 0.6f;

        [Header("動き")]
        [Tooltip("各行が下からせり上がってくる時間")]
        [SerializeField] private float introDuration = 0.45f;
        [Tooltip("行ごとの登場のずれ")]
        [SerializeField] private float introStagger = 0.08f;

        private Row row = Row.Players;
        private int playerCount = 1;
        private int levelIndex;
        private bool transitioning;
        // スティックは倒しっぱなしで何度も進まないよう、一度戻すまで次を受け付けない
        private bool stickHeld;

        private float time;
        private Vector2[] rowBasePositions;
        private Vector2 arrowLeftBase;
        private Vector2 arrowRightBase;
        // 値が変わったときに「ポン」と弾ませる量。毎フレーム 0 に戻っていく
        private float countPunch;
        private float arrowLeftPunch;
        private float arrowRightPunch;
        private float startPunch;
        private float descriptionFade = 1f;
        private float[] cardPunch;
        private float[] chipPunch;
        private float[] cardScale;
        private float[] chipScale;
        private float cursorY;

        /// <summary>この画面で出す文字すべて。フォントに前もって字を入れておくのに使う。</summary>
        public static string CollectDisplayCharacters(GameSetupMenu menu)
        {
            var sb = new StringBuilder("0123456789P人");
            sb.Append(CpuLabel);
            if (menu != null)
            {
                foreach (var s in menu.difficultyNames) sb.Append(s);
                foreach (var s in menu.difficultyBlurbs) sb.Append(s);
            }
            return sb.ToString();
        }

        private void Start()
        {
            // 前回選んだ内容を初期値にする（試合後に戻ってきたとき用）
            playerCount = GameSetup.HasSelection ? GameSetup.HumanPlayerCount : 1;
            levelIndex = Mathf.Max(0, Array.IndexOf(Levels, DifficultySettings.Selected));

            rowBasePositions = new Vector2[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i]?.root != null) rowBasePositions[i] = rows[i].root.anchoredPosition;
            }
            if (playerArrowLeft != null) arrowLeftBase = playerArrowLeft.rectTransform.anchoredPosition;
            if (playerArrowRight != null) arrowRightBase = playerArrowRight.rectTransform.anchoredPosition;
            cardPunch = new float[cards.Length];
            chipPunch = new float[chips.Length];
            cardScale = new float[cards.Length];
            chipScale = new float[chips.Length];
            for (int i = 0; i < cardScale.Length; i++) cardScale[i] = 1f;
            for (int i = 0; i < chipScale.Length; i++) chipScale[i] = 1f;
            cursorY = RowY(row);

            ApplyTexts();
            Animate(0f);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            time += dt;

            if (!transitioning && time > introStagger * RowCount)
            {
                var input = ReadInput();
                if (input.vertical != 0) row = (Row)(((int)row - input.vertical + RowCount) % RowCount);
                if (input.horizontal != 0) ChangeValue(input.horizontal);
                if (input.confirm) Confirm();
                else if (input.back) Back();
            }

            Animate(dt);
        }

        private void ChangeValue(int delta)
        {
            switch (row)
            {
                case Row.Players:
                {
                    int next = Mathf.Clamp(playerCount + delta, GameSetup.MinPlayers, GameSetup.MaxPlayers);
                    if (delta < 0) arrowLeftPunch = 1f;
                    else arrowRightPunch = 1f;
                    if (next == playerCount) return;

                    // 人間になった・CPU に戻ったカードを弾ませる
                    int changed = delta > 0 ? next - 1 : playerCount - 1;
                    if (changed >= 0 && changed < cardPunch.Length) cardPunch[changed] = 1f;
                    playerCount = next;
                    countPunch = 1f;
                    break;
                }
                case Row.Difficulty:
                {
                    int next = Mathf.Clamp(levelIndex + delta, 0, Levels.Length - 1);
                    if (next == levelIndex) return;
                    levelIndex = next;
                    chipPunch[levelIndex] = 1f;
                    descriptionFade = 0f;
                    break;
                }
                default:
                    return;
            }
            ApplyTexts();
        }

        private void Confirm()
        {
            if (row != Row.Start)
            {
                row++;
                return;
            }

            startPunch = 1f;
            GameSetup.HumanPlayerCount = playerCount;
            DifficultySettings.Selected = Levels[levelIndex];
            LoadScene(rallySceneName);
        }

        private void Back()
        {
            if (string.IsNullOrEmpty(titleSceneName)) return;
            LoadScene(titleSceneName);
        }

        private void LoadScene(string sceneName)
        {
            transitioning = true;
            SceneLoader.Instance.LoadSceneAsync(sceneName, useFade: true, ct: destroyCancellationToken).Forget();
        }

        // ==================================================
        // 表示
        // ==================================================

        /// <summary>選んだ値が変わったときだけ文字を書き換える。</summary>
        private void ApplyTexts()
        {
            if (playerCountText != null) playerCountText.text = $"{playerCount}<size=55%>{PlayerCountSuffix}</size>";

            for (int i = 0; i < cards.Length; i++)
            {
                var view = cards[i];
                if (view == null) continue;
                bool human = i < playerCount;
                if (view.badge != null) view.badge.text = human ? $"{i + 1}P" : $"<size=60%>{CpuLabel}</size>";
            }

            for (int i = 0; i < chips.Length; i++)
            {
                if (chips[i]?.label != null && i < difficultyNames.Length) chips[i].label.text = difficultyNames[i];
            }

            if (difficultyDescription != null)
            {
                difficultyDescription.text = levelIndex < difficultyBlurbs.Length ? difficultyBlurbs[levelIndex] : "";
            }
        }

        private void Animate(float dt)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(time * 5f);

            // 行：下からせり上がって登場し、選ばれている行は枠が光る
            for (int i = 0; i < rows.Length; i++)
            {
                var view = rows[i];
                if (view?.root == null) continue;
                float t = Mathf.Clamp01((time - i * introStagger) / introDuration);
                float ease = EaseOutBack(t);
                bool selected = i == (int)row;

                view.root.anchoredPosition = rowBasePositions[i] + Vector2.down * (1f - ease) * 120f;
                if (view.group != null) view.group.alpha = Mathf.Clamp01(t * 2f);
                float scale = Damp(view.root.localScale.x, selected ? 1.02f : 1f, 14f, dt);
                view.root.localScale = Vector3.one * scale;

                if (view.frame != null)
                {
                    var c = view.frame.color;
                    c.a = Damp(c.a, selected ? Mathf.Lerp(0.55f, 1f, pulse) : 0f, 16f, dt);
                    view.frame.color = c;
                }
            }

            // 選んでいる行を指す矢印
            if (cursor != null)
            {
                cursorY = Damp(cursorY, RowY(row), 18f, dt);
                cursor.anchoredPosition = new Vector2(RowLeft(row) - 46f + Mathf.Sin(time * 8f) * 8f, cursorY);
                cursor.gameObject.SetActive(time > introStagger * RowCount);
            }

            // 人数
            countPunch = Decay(countPunch, dt);
            if (playerCountText != null) playerCountText.rectTransform.localScale = Vector3.one * (1f + 0.35f * countPunch);
            arrowLeftPunch = Decay(arrowLeftPunch, dt);
            arrowRightPunch = Decay(arrowRightPunch, dt);
            bool playersRow = row == Row.Players;
            AnimateArrow(playerArrowLeft, arrowLeftBase, -1f, arrowLeftPunch, playerCount > GameSetup.MinPlayers, playersRow, pulse);
            AnimateArrow(playerArrowRight, arrowRightBase, 1f, arrowRightPunch, playerCount < GameSetup.MaxPlayers, playersRow, pulse);

            for (int i = 0; i < cards.Length; i++)
            {
                var view = cards[i];
                if (view?.root == null) continue;
                bool human = i < playerCount;
                cardPunch[i] = Decay(cardPunch[i], dt);

                cardScale[i] = Damp(cardScale[i], human ? 1f : 0.9f, 12f, dt);
                view.root.localScale = Vector3.one * cardScale[i] * (1f + 0.2f * cardPunch[i]);
                // 人間のカードは少しずつずらしてふわふわ浮かせる
                float bob = human ? Mathf.Sin(time * 3f + i * 0.9f) * 4f : 0f;
                view.root.localRotation = Quaternion.Euler(0f, 0f, human ? Mathf.Sin(time * 2f + i) * 1.2f : 0f);
                if (view.card != null)
                {
                    view.card.color = Color.Lerp(view.card.color, human ? playerColors[i % playerColors.Length] : cpuCardColor, 1f - Mathf.Exp(-12f * dt));
                    view.card.rectTransform.anchoredPosition = new Vector2(0f, bob);
                }
                if (view.badge != null) view.badge.alpha = Damp(view.badge.alpha, human ? 1f : 0.75f, 12f, dt);
            }

            // 難易度
            for (int i = 0; i < chips.Length; i++)
            {
                var view = chips[i];
                if (view?.root == null) continue;
                bool selected = i == levelIndex;
                var color = difficultyColors[i % difficultyColors.Length];
                chipPunch[i] = Decay(chipPunch[i], dt);

                chipScale[i] = Damp(chipScale[i], selected ? 1.08f : 0.94f, 14f, dt);
                view.root.localScale = Vector3.one * chipScale[i] * (1f + 0.18f * chipPunch[i]);
                if (view.chip != null) view.chip.color = Color.Lerp(view.chip.color, selected ? color : chipIdleColor, 1f - Mathf.Exp(-14f * dt));
                if (view.label != null) view.label.color = Color.Lerp(view.label.color, selected ? Color.white : color, 1f - Mathf.Exp(-14f * dt));
                if (view.frame != null)
                {
                    var c = new Color(0.16f, 0.14f, 0.32f);
                    c.a = selected ? (row == Row.Difficulty ? Mathf.Lerp(0.5f, 1f, pulse) : 0.6f) : 0f;
                    view.frame.color = c;
                }
                if (view.bombs != null)
                {
                    for (int b = 0; b < view.bombs.Length; b++)
                    {
                        if (view.bombs[b] == null) continue;
                        view.bombs[b].color = new Color(1f, 1f, 1f, selected ? 1f : 0.45f);
                        // 選ばれているチップの爆弾は順番に跳ねる
                        float hop = selected ? Mathf.Max(0f, Mathf.Sin(time * 6f - b * 0.6f)) * 6f : 0f;
                        var rt = view.bombs[b].rectTransform;
                        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, hop);
                    }
                }
            }
            descriptionFade = Mathf.MoveTowards(descriptionFade, 1f, dt * 5f);
            if (difficultyDescription != null)
            {
                difficultyDescription.alpha = descriptionFade;
                difficultyDescription.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, EaseOutBack(descriptionFade));
            }

            // スタート
            startPunch = Decay(startPunch, dt);
            bool startRow = row == Row.Start;
            if (startButton != null)
            {
                float s = startRow ? 1f + 0.04f * pulse : 0.94f;
                startButton.localScale = Vector3.one * (s + 0.25f * startPunch);
            }
            if (startButtonImage != null) startButtonImage.color = Color.Lerp(startButtonImage.color, startRow ? startColor : startIdleColor, 1f - Mathf.Exp(-12f * dt));
            if (startGlow != null)
            {
                startGlow.color = new Color(startColor.r, startColor.g, startColor.b, startRow ? Mathf.Lerp(0.25f, 0.6f, pulse) : 0f);
                startGlow.rectTransform.localScale = Vector3.one * (startRow ? 1f + 0.08f * pulse : 0.9f);
            }

            // 背景
            if (stripes != null)
            {
                var uv = stripes.uvRect;
                uv.x = Mathf.Repeat(uv.x + dt * 0.04f, 1f);
                stripes.uvRect = uv;
            }
        }

        private void AnimateArrow(Image arrow, Vector2 basePos, float side, float punch, bool canMove, bool rowSelected, float pulse)
        {
            if (arrow == null) return;
            float idleNudge = rowSelected && canMove ? pulse * 6f : 0f;
            arrow.rectTransform.anchoredPosition = basePos + new Vector2(side * (idleNudge + punch * 18f), 0f);
            arrow.rectTransform.localScale = Vector3.one * (1f + 0.3f * punch);
            var c = arrow.color;
            c.a = !canMove ? 0.15f : rowSelected ? 1f : 0.45f;
            arrow.color = c;
        }

        private float RowY(Row r)
        {
            int i = (int)r;
            if (rowBasePositions == null || i >= rowBasePositions.Length) return 0f;
            return rowBasePositions[i].y;
        }

        private float RowLeft(Row r)
        {
            int i = (int)r;
            if (rows[i]?.root == null) return 0f;
            return rowBasePositions[i].x - rows[i].root.rect.width * 0.5f;
        }

        private static float Damp(float current, float target, float speed, float dt)
        {
            return Mathf.Lerp(current, target, 1f - Mathf.Exp(-speed * dt));
        }

        private static float Decay(float value, float dt) => Mathf.MoveTowards(value, 0f, dt * 4f);

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float x = t - 1f;
            return 1f + c3 * x * x * x + c1 * x * x;
        }

        // ==================================================
        // 入力
        // ==================================================

        private (int vertical, int horizontal, bool confirm, bool back) ReadInput()
        {
            int vertical = 0;
            int horizontal = 0;
            bool confirm = false;
            bool back = false;

            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.wKey.wasPressedThisFrame) vertical = 1;
                if (keyboard.downArrowKey.wasPressedThisFrame || keyboard.sKey.wasPressedThisFrame) vertical = -1;
                if (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame) horizontal = -1;
                if (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame) horizontal = 1;
                confirm |= keyboard.enterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame;
                back |= keyboard.escapeKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame;
            }

            bool anyStick = false;
            foreach (var pad in Gamepad.all)
            {
                if (pad.dpad.up.wasPressedThisFrame) vertical = 1;
                if (pad.dpad.down.wasPressedThisFrame) vertical = -1;
                if (pad.dpad.left.wasPressedThisFrame) horizontal = -1;
                if (pad.dpad.right.wasPressedThisFrame) horizontal = 1;
                confirm |= pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame;
                back |= pad.buttonEast.wasPressedThisFrame;

                var stick = pad.leftStick.ReadValue();
                if (stick.magnitude < stickThreshold) continue;
                anyStick = true;
                if (stickHeld) continue;
                stickHeld = true;
                if (Mathf.Abs(stick.y) >= Mathf.Abs(stick.x)) vertical = stick.y > 0f ? 1 : -1;
                else horizontal = stick.x > 0f ? 1 : -1;
            }
            if (!anyStick) stickHeld = false;

            return (vertical, horizontal, confirm, back);
        }
    }
}
