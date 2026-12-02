using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace BomberRally
{
    /// <summary>試合前のカメラ演出の種類。</summary>
    public enum IntroStyle
    {
        /// <summary>見せ場（遊ぶ子ども・消火する店員）に寄ってから、空へ飛び上がってステージ全体を見せ、試合のカメラに着地する。</summary>
        Showcase,
        /// <summary>ステージ中央で勢いをつけて 360 度回り、そのまま後ろへ引いて試合のカメラに着地する。</summary>
        Orbit,
    }

    /// <summary>
    /// インゲームに入ったとき、ラリーの前に流す短いカメラ演出（4〜5 秒）。上下に黒帯が出て、左下にステージ名が出る。
    /// 演出の間、公園の子どもは怖がらずに楽しく遊び、ガソリンスタンドは給油機が燃えていて店員が消火器で消している。
    /// どちらの演出でも、最後は試合のカメラの位置へそのまま着地するので切り替えの継ぎ目がない。
    /// Enter / Space / Esc（ゲームパッドは A / Start）で飛ばせる。
    /// RallyManager.Intro に自分を登録して動く。シーンに置かなくても、RallyManager があるシーンには自動で付く。
    /// </summary>
    public class IntroCameraDirector : MonoBehaviour, IRallyIntro
    {
        [Header("参照（未設定なら自動で探す）")]
        [SerializeField] private RallyManager manager;
        [SerializeField] private StageLoader stageLoader;
        [Tooltip("動かすカメラ。未設定なら Camera.main")]
        [SerializeField] private Camera targetCamera;
        [Tooltip("ステージの中央。未設定なら DiamondFormation の位置")]
        [SerializeField] private Transform center;

        [Header("演出")]
        [SerializeField] private IntroStyle style = IntroStyle.Showcase;
        [Tooltip("オンなら、このシーンで最初の試合の前だけ流す（やり直しでは流さない）")]
        [SerializeField] private bool onlyFirstGame = true;
        [SerializeField] private bool skippable = true;

        [Header("見せ場に寄る（Showcase）")]
        [SerializeField] private float closeDuration = 2f;
        [Tooltip("見せ場からどれだけ離れて映すか")]
        [SerializeField] private float closeDistance = 4f;
        [SerializeField] private float closeHeight = 1.4f;
        [Tooltip("寄りの間に見せ場の周りを回り込む角度")]
        [SerializeField] private float closeArc = 35f;
        [Tooltip("切り替わった瞬間の画角。ここから一気にズームする")]
        [SerializeField] private float closePunchFov = 60f;
        [SerializeField] private float closeFov = 34f;
        [Tooltip("カメラを傾ける角度（ダッチアングル）")]
        [SerializeField] private float closeRoll = 7f;
        [Tooltip("空へ飛び上がって試合のカメラに着地するまでの秒数")]
        [SerializeField] private float flyDuration = 2.4f;
        [Tooltip("飛び上がる高さ（試合のカメラの高さに対する倍率）")]
        [SerializeField] private float flyApexScale = 1.6f;
        [Tooltip("公園で、この距離以内に集まっている子どもを 1 つの見せ場とみなす")]
        [SerializeField] private float kidClusterRadius = 3.5f;

        [Header("ガソリンスタンドの寄り（Showcase）")]
        [Tooltip("炎の強さ（小さいほど早く消し終わる）")]
        [SerializeField, Range(0.2f, 1f)] private float introFire = 0.75f;
        [Tooltip("店員の立ち位置。いつもの位置（給油機の真外側）からカメラ側へ回り込ませる角度。給油機の陰に隠れないようにする")]
        [SerializeField] private float staffAngle = 45f;
        [Tooltip("給油機の真横からどれだけ離れて映すか。斜め横から、店員・給油機・奥のプレイヤーをまとめて入れる")]
        [SerializeField] private float gasSideDistance = 4f;
        [Tooltip("中央（プレイヤー側）へどれだけ寄せて映すか")]
        [SerializeField] private float gasInwardDistance = 4.5f;
        [SerializeField] private float gasCameraHeight = 2.3f;
        [SerializeField] private float gasPunchFov = 70f;
        [SerializeField] private float gasFov = 48f;
        [Tooltip("寄りの間に回り込む角度")]
        [SerializeField] private float gasArc = 18f;

        [Header("中央で回る（Orbit）")]
        [SerializeField] private float spinDuration = 2.4f;
        [SerializeField] private float spinHeight = 1.5f;
        [SerializeField] private float spinPitch = 6f;
        [SerializeField] private float spinFov = 62f;
        [Tooltip("一番速く回っているときに広げる画角（スピード感）")]
        [SerializeField] private float spinFastFov = 85f;
        [Tooltip("回りながら傾ける角度")]
        [SerializeField] private float spinRoll = 10f;
        [Tooltip("回り終わってから試合のカメラまで引く秒数")]
        [SerializeField] private float pullBackDuration = 1.5f;

        [Header("画面の飾り")]
        [Tooltip("上下の黒帯の高さ（1080p 換算）")]
        [SerializeField] private float letterboxHeight = 120f;
        [SerializeField] private Color accentColor = new Color(1f, 0.62f, 0.15f);
        [SerializeField] private string parkTitle = "公園";
        [SerializeField] private string gasStationTitle = "ガソリンスタンド";
        [Tooltip("手持ちカメラのような細かい揺れ（度）")]
        [SerializeField] private float handheldShake = 0.6f;

        [Header("終わったとき")]
        public UnityEvent onIntroFinished;

        /// <summary>演出が終わった（飛ばした・やり直しで止まったときも含む）。</summary>
        public event Action IntroFinished;

        public bool IsPlaying { get; private set; }

        public IntroStyle Style
        {
            get => style;
            set => style = value;
        }

        private bool played;
        private bool skipped;
        private int startFrame;
        private float clock;
        private float totalDuration;
        private Vector3 savedPosition;
        private Quaternion savedRotation;
        private float savedFov;
        private readonly List<ScaredBystander> playingKids = new List<ScaredBystander>();
        private GasStationReaction gasStation;
        private FuelPump burningPump;
        private IntroOverlay overlay;

        // ---- 自動で付ける ----

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterAutoAttach()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        /// <summary>sceneLoaded は Awake のあと・Start の前に来るので、RallyManager.Start で試合が始まる前に間に合う。</summary>
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            var rally = FindFirstObjectByType<RallyManager>();
            if (rally == null || FindFirstObjectByType<IntroCameraDirector>(FindObjectsInactive.Include) != null) return;
            rally.gameObject.AddComponent<IntroCameraDirector>();
        }

        // ---- 準備 ----

        private void Awake()
        {
            if (manager == null) manager = FindFirstObjectByType<RallyManager>();
            if (stageLoader == null) stageLoader = FindFirstObjectByType<StageLoader>();
            if (center == null)
            {
                var formation = FindFirstObjectByType<DiamondFormation>();
                if (formation != null) center = formation.transform;
            }
            if (manager != null) manager.Intro = this;
        }

        private void OnDestroy()
        {
            if (manager != null && ReferenceEquals(manager.Intro, this)) manager.Intro = null;
        }

        public bool ShouldPlay(DifficultySettings settings)
        {
            if (!isActiveAndEnabled) return false;
            if (onlyFirstGame && played) return false;
            if (targetCamera == null) targetCamera = Camera.main;
            return targetCamera != null;
        }

        // ---- 演出 ----

        public IEnumerator Play(DifficultySettings settings)
        {
            played = true;
            IsPlaying = true;
            skipped = false;
            startFrame = Time.frameCount;
            clock = 0f;

            var cam = targetCamera.transform;
            savedPosition = cam.position;
            savedRotation = cam.rotation;
            savedFov = targetCamera.fieldOfView;

            var stage = stageLoader != null ? stageLoader.Current : null;
            SetupStage(stage);
            ShowOverlay(settings, stage);

            if (style == IntroStyle.Orbit)
            {
                totalDuration = spinDuration + pullBackDuration;
                yield return OrbitIntro(cam);
            }
            else
            {
                totalDuration = closeDuration + flyDuration;
                yield return ShowcaseIntro(cam);
            }

            Finish(skipped);
        }

        public void Cancel()
        {
            if (IsPlaying) Finish(true);
        }

        /// <summary>見せ場にズームで寄り、空へ飛び上がってステージ全体を見せ、試合のカメラに着地する。</summary>
        private IEnumerator ShowcaseIntro(Transform cam)
        {
            var c = CenterPosition;
            var focus = FindFocus(c);
            var dir = Flat(focus - c, savedRotation * Vector3.forward);

            // ① 見せ場の寄り：横へ回り込みながら一気にズームする
            Vector3 closePos = default;
            Quaternion closeRot = default;
            bool gas = burningPump != null;
            var gasLook = gas ? GasLookPoint(c) : Vector3.zero;
            var gasSide = gas ? GasSideAxis(c) : Vector3.zero;
            float punchFov = gas ? gasPunchFov : closePunchFov;
            float settleFov = gas ? gasFov : closeFov;
            yield return Animate(closeDuration, t =>
            {
                Vector3 target;
                if (gas)
                {
                    // 給油機を斜め横から映す。手前に消火する店員、横に奥のプレイヤーが入る
                    target = gasLook;
                    var outward = Flat(burningPump.transform.position - c, dir);
                    var basePos = burningPump.transform.position + gasSide * gasSideDistance - outward * gasInwardDistance;
                    float angle = Mathf.Lerp(-gasArc * 0.5f, gasArc * 0.5f, EaseInOut(t));
                    var offset = Quaternion.AngleAxis(angle, Vector3.up) * (basePos - target);
                    offset.y = 0f;
                    closePos = target + offset * Mathf.Lerp(1f, 0.9f, t);
                    closePos.y = burningPump.transform.position.y + gasCameraHeight;
                }
                else
                {
                    // 公園：中央側から子どもたちを映す
                    target = FindFocus(c) + Vector3.up * 0.7f;
                    float angle = Mathf.Lerp(-closeArc * 0.5f, closeArc * 0.5f, EaseInOut(t));
                    var offset = Quaternion.AngleAxis(angle, Vector3.up) * -dir * Mathf.Lerp(closeDistance, closeDistance * 0.85f, t);
                    closePos = target + offset + Vector3.up * (closeHeight - 0.7f);
                }
                closeRot = Quaternion.LookRotation(target - closePos) * Quaternion.Euler(0f, 0f, Mathf.Lerp(closeRoll, closeRoll * 0.4f, t));
                cam.SetPositionAndRotation(closePos, closeRot * Handheld(1f));
                // 切り替わった瞬間に広い画角から一気にズームし、そのあとじわっと寄る
                float punch = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 0.18f), 3f);
                targetCamera.fieldOfView = Mathf.Lerp(punchFov, settleFov, punch) - 3f * t;
            });
            if (skipped) yield break;

            // ② 空へ飛び上がってステージ全体を見せ、弧を描いて試合のカメラに着地する
            var startPos = cam.position;
            var startRot = closeRot;
            float startFov = targetCamera.fieldOfView;
            float apexHeight = Mathf.Max(savedPosition.y - c.y, 4f) * flyApexScale;
            var apex = c - dir * (closeDistance * 0.5f) + Vector3.up * apexHeight;
            yield return Animate(flyDuration, t =>
            {
                // 飛び出しは速く、着地はゆっくり
                float e = 1f - Mathf.Pow(1f - t, 3f);
                var pos = Bezier(startPos, apex, savedPosition, e);
                var look = Vector3.Lerp(focus, c, Mathf.Clamp01(e * 1.6f));
                var follow = Quaternion.LookRotation(look - pos);
                var rot = Quaternion.Slerp(startRot, follow, Mathf.Clamp01(e * 3f));
                rot = Quaternion.Slerp(rot, savedRotation, Smooth(Mathf.InverseLerp(0.55f, 1f, e)));
                cam.SetPositionAndRotation(pos, rot * Handheld(1f - e));
                targetCamera.fieldOfView = Mathf.Lerp(startFov, savedFov, Smooth(e));
            });
        }

        /// <summary>中央で勢いよく 360 度回り、そのまま後ろへ引いて試合のカメラに着地する。</summary>
        private IEnumerator OrbitIntro(Transform cam)
        {
            var c = CenterPosition;
            var forward = Flat(savedRotation * Vector3.forward, Vector3.forward);
            float baseYaw = Quaternion.LookRotation(forward).eulerAngles.y;
            var spinPos = c + Vector3.up * spinHeight;

            // ① 中央で回る：ゆっくり回り出し、真ん中で一番速く、最後はゆっくり正面で止まる
            yield return Animate(spinDuration, t =>
            {
                float e = t * t * t * (t * (6f * t - 15f) + 10f);
                float speed = Mathf.Sin(t * Mathf.PI);
                float yaw = baseYaw + 360f * e;
                var rot = Quaternion.Euler(spinPitch, yaw, -spinRoll * speed);
                cam.SetPositionAndRotation(spinPos, rot * Handheld(0.6f));
                targetCamera.fieldOfView = Mathf.Lerp(spinFov, spinFastFov, speed * speed);
            });
            if (skipped) yield break;

            // ② 正面を向いたまま、後ろ上へ引いて試合のカメラに着地する
            var startRot = Quaternion.Euler(spinPitch, baseYaw, 0f);
            var mid = new Vector3(c.x, Mathf.Lerp(spinPos.y, savedPosition.y, 0.2f), c.z) - forward * 1.5f;
            yield return Animate(pullBackDuration, t =>
            {
                float e = 1f - Mathf.Pow(1f - t, 3f);
                var pos = Bezier(spinPos, mid, savedPosition, e);
                cam.SetPositionAndRotation(pos, Quaternion.Slerp(startRot, savedRotation, Smooth(e)) * Handheld(1f - e));
                targetCamera.fieldOfView = Mathf.Lerp(spinFov, savedFov, Smooth(e));
            });
        }

        /// <summary>ガソリンスタンドの寄りで見る点。給油機の少し外側（店員が立つあたり）の胸の高さ。</summary>
        private Vector3 GasLookPoint(Vector3 c)
        {
            var pump = burningPump.transform.position;
            var outward = Flat(pump - c, Vector3.forward);
            return pump + outward * 0.6f + Vector3.up * 1.1f;
        }

        /// <summary>
        /// ガソリンスタンドの寄りでカメラを置く横の向き。店員の持ち場がある側（物が少なく開けている側）を選ぶ。
        /// </summary>
        private Vector3 GasSideAxis(Vector3 c)
        {
            var pump = burningPump.transform.position;
            var outward = Flat(pump - c, Vector3.forward);
            var side = Vector3.Cross(Vector3.up, outward);
            var staff = gasStation.Staff;
            var hint = (staff != null ? staff.transform.position : c) - pump;
            if (Vector3.Dot(side, hint) < 0f) side = -side;
            return side;
        }

        /// <summary>見せ場の位置。ガソリンスタンドは燃える給油機と店員の間、公園は子どもが一番集まっているところ。</summary>
        private Vector3 FindFocus(Vector3 c)
        {
            if (burningPump != null)
            {
                var pump = burningPump.transform.position;
                var staff = gasStation.Staff;
                return staff != null ? Vector3.Lerp(pump, staff.transform.position, 0.4f) : pump;
            }

            if (playingKids.Count == 0) return c + Flat(savedRotation * Vector3.forward, Vector3.forward) * 4f;
            Vector3 best = c;
            int bestCount = 0;
            float r2 = kidClusterRadius * kidClusterRadius;
            foreach (var kid in playingKids)
            {
                if (kid == null) continue;
                var p = kid.transform.position;
                var sum = Vector3.zero;
                int count = 0;
                foreach (var other in playingKids)
                {
                    if (other == null || (other.transform.position - p).sqrMagnitude > r2) continue;
                    sum += other.transform.position;
                    count++;
                }
                if (count > bestCount)
                {
                    bestCount = count;
                    best = sum / count;
                }
            }
            return best;
        }

        /// <summary>ステージの人や物を演出用の状態にする。</summary>
        private void SetupStage(GameObject stage)
        {
            playingKids.Clear();
            gasStation = null;
            burningPump = null;
            if (stage == null) return;

            gasStation = stage.GetComponentInChildren<GasStationReaction>();
            if (gasStation != null)
            {
                // ガソリンスタンド：始まる前からもう燃えていて、店員が必死に消している
                burningPump = gasStation.IgniteForIntro(introFire);
                if (burningPump == null) return;
                // 店員はカメラ側（持ち場側）へ回り込んだ位置に立たせて、給油機の陰に隠れないようにする
                var c = CenterPosition;
                var outward = Flat(burningPump.transform.position - c, Vector3.forward);
                float sign = Vector3.Dot(Vector3.Cross(Vector3.up, outward), GasSideAxis(c)) >= 0f ? 1f : -1f;
                gasStation.SendStaff(burningPump, immediately: true, standAngle: sign * staffAngle);
                return;
            }

            // 公園など：演出の間だけ、怖がらずに楽しく遊ぶ
            foreach (var bystander in stage.GetComponentsInChildren<ScaredBystander>())
            {
                if (bystander.GetComponent<GasStationStaff>() != null) continue;
                bystander.Playing = true;
                playingKids.Add(bystander);
            }
        }

        private void ShowOverlay(DifficultySettings settings, GameObject stage)
        {
            if (overlay == null) overlay = IntroOverlay.Create(transform, letterboxHeight, accentColor);
            overlay.gameObject.SetActive(true);
            string stageName = stage == null ? "" : gasStation != null ? gasStationTitle : parkTitle;
            string time = settings == null ? "" : settings.timeOfDay switch
            {
                StageTimeOfDay.Day => "昼",
                StageTimeOfDay.Evening => "夕方",
                _ => "夜",
            };
            string detail = settings == null ? time : $"{time}  /  {(settings.displayName ?? "").ToUpperInvariant()}";
            overlay.SetText(stageName, detail);
            overlay.SetBars(0f);
            overlay.SetTitle(0f);
        }

        /// <summary>演出全体の時計に合わせて、黒帯とステージ名を出し入れする。</summary>
        private void UpdateOverlay()
        {
            if (overlay == null) return;
            float remain = totalDuration - clock;
            overlay.SetBars(Mathf.Min(clock / 0.35f, remain / 0.45f));
            // ステージ名は少し遅れて滑り込み、着地の前に引っ込む
            overlay.SetTitle(Mathf.Min((clock - 0.3f) / 0.5f, (remain - 0.6f) / 0.35f));
        }

        /// <param name="interrupted">飛ばした・やり直しで止まったとき true。店員もすぐ持ち場へ戻す</param>
        private void Finish(bool interrupted)
        {
            foreach (var kid in playingKids) if (kid != null) kid.Playing = false;
            playingKids.Clear();
            // 最後まで見たときは、消し終わった店員は自分で歩いて持ち場へ戻る
            if (gasStation != null && interrupted) gasStation.ResetStage();
            else if (burningPump != null && burningPump.IsBurning) burningPump.ResetState();
            gasStation = null;
            burningPump = null;

            if (targetCamera != null)
            {
                targetCamera.transform.SetPositionAndRotation(savedPosition, savedRotation);
                targetCamera.fieldOfView = savedFov;
            }
            if (overlay != null) overlay.gameObject.SetActive(false);

            IsPlaying = false;
            IntroFinished?.Invoke();
            onIntroFinished?.Invoke();
        }

        // ---- 道具 ----

        private Vector3 CenterPosition
        {
            get
            {
                if (center != null) return center.position;
                if (stageLoader != null) return stageLoader.transform.position;
                return Vector3.zero;
            }
        }

        /// <summary>duration 秒かけて step(0→1) を呼び続ける。飛ばされたらそこで止まる。</summary>
        private IEnumerator Animate(float duration, Action<float> step)
        {
            duration = Mathf.Max(0.01f, duration);
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                if (SkipPressed())
                {
                    skipped = true;
                    yield break;
                }
                step(elapsed / duration);
                UpdateOverlay();
                yield return null;
                clock += Time.deltaTime;
            }
            step(1f);
        }

        /// <summary>手持ちカメラのような細かい揺れ。weight で強さを変える。</summary>
        private Quaternion Handheld(float weight)
        {
            if (handheldShake <= 0f || weight <= 0f) return Quaternion.identity;
            float t = clock * 1.3f;
            float a = handheldShake * weight;
            return Quaternion.Euler(
                (Mathf.PerlinNoise(t, 3.1f) - 0.5f) * 2f * a,
                (Mathf.PerlinNoise(7.7f, t) - 0.5f) * 2f * a,
                0f);
        }

        private bool SkipPressed()
        {
            // 試合を始めたときの押下で、すぐ飛ばしてしまわないようにする
            if (!skippable || Time.frameCount <= startFrame + 1) return false;
            var keyboard = Keyboard.current;
            if (keyboard != null &&
                (keyboard.enterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame))
            {
                return true;
            }
            foreach (var pad in Gamepad.all)
            {
                if (pad.startButton.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame) return true;
            }
            return false;
        }

        /// <summary>水平にした向き。ほぼ 0 なら fallback を水平にして使う。</summary>
        private static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            if (v.sqrMagnitude < 0.25f)
            {
                v = fallback;
                v.y = 0f;
                if (v.sqrMagnitude < 0.0001f) v = Vector3.forward;
            }
            return v.normalized;
        }

        private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
        {
            float u = 1f - t;
            return u * u * a + 2f * u * t * b + t * t * c;
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static float EaseInOut(float t) => Smooth(t);
    }
}
