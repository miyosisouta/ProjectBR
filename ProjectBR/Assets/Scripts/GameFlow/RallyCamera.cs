using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BomberRally
{
    /// <summary>
    /// ラリー中のカメラ。シーンに置いたカメラの位置（試合のカメラ）を基準に、角度はそのままで前後に寄ったり引いたりする。
    /// ラリーが遅いうちは少し寄って迫力を出し、爆弾が速くなるほど段階的に引いて、速い爆弾でも全員が画面に収まるようにする。
    /// 寄っている間だけ、爆弾の方へ少しだけ注視点を寄せる（引くほど追わなくなる）。
    ///
    /// カメラは実行時に作る "RallyCameraRig" の子にして、このリグを動かす。
    /// 打ち返し・爆発の画面揺れはカメラの localPosition を揺らすので、リグが動いていても揺れと喧嘩しない。
    /// 試合前の演出（IntroCameraDirector）の間は動かさない。
    /// シーンに置かなくても、RallyManager があるシーンには自動で付く。
    /// </summary>
    public class RallyCamera : MonoBehaviour
    {
        [Serializable]
        public struct Stage
        {
            [Tooltip("この段階に入る爆弾の速さの度合い（最初の速さで 0、最速で 1）")]
            [Range(0f, 1f)] public float minSpeedRatio;
            [Tooltip("試合のカメラの距離に掛ける倍率。1 より小さいと寄り、大きいと引き")]
            public float distanceScale;
            [Tooltip("注視点を爆弾の方へ寄せる割合（0 で中央のまま）")]
            [Range(0f, 1f)] public float follow;

            public Stage(float minSpeedRatio, float distanceScale, float follow)
            {
                this.minSpeedRatio = minSpeedRatio;
                this.distanceScale = distanceScale;
                this.follow = follow;
            }
        }

        [Header("参照（未設定なら自動で探す）")]
        [SerializeField] private RallyManager manager;
        [Tooltip("動かすカメラ。未設定なら Camera.main")]
        [SerializeField] private Camera targetCamera;
        [Tooltip("ステージの中央。未設定なら DiamondFormation の位置")]
        [SerializeField] private Transform center;

        [Header("段階（速さの度合いが小さい順に並べる）")]
        [SerializeField] private Stage[] stages =
        {
            new Stage(0f, 0.68f, 0.22f),
            new Stage(0.35f, 0.8f, 0.1f),
            new Stage(0.7f, 0.92f, 0f),
        };
        [Tooltip("一度上がった段階から下がるときの余裕。速さが境目付近で揺れても段階が行ったり来たりしないようにする")]
        [SerializeField, Range(0f, 0.3f)] private float hysteresis = 0.08f;

        [Header("動き")]
        [Tooltip("段階が変わったとき、新しい距離に落ち着くまでのおおよその秒数")]
        [SerializeField] private float zoomSmoothTime = 0.55f;
        [Tooltip("注視点が爆弾を追う滑らかさ（秒）。大きいほどゆったり追う")]
        [SerializeField] private float followSmoothTime = 0.35f;
        [Tooltip("注視点を中央から離してよい最大の距離")]
        [SerializeField] private float maxFollowOffset = 2f;
        [Header("生存人数")]
        [Tooltip("残り 3 人のとき、段階の距離にさらに掛ける倍率")]
        [SerializeField] private float threeAliveScale = 0.93f;
        [Tooltip("残り 2 人以下のとき、段階の距離にさらに掛ける倍率")]
        [SerializeField] private float twoAliveScale = 0.85f;
        [Tooltip("注視点を生き残っている人たちの真ん中へ寄せる割合（0 でステージ中央のまま）。寄っても全員が画面に収まるようにする")]
        [SerializeField, Range(0f, 1f)] private float aliveCenterFollow = 1f;
        [Tooltip("脱落者が出たあと、新しい真ん中へ移るまでのおおよその秒数")]
        [SerializeField] private float aliveCenterSmoothTime = 0.8f;

        [Header("画角")]
        [Tooltip("段階が上がったときに、少しずつ画角を広げてまた戻す量（度）。0 で無効")]
        [SerializeField] private float stageUpFovKick = 4f;
        [Tooltip("画角が広がりきるまでの秒数")]
        [SerializeField] private float fovKickRiseTime = 0.6f;
        [Tooltip("広がりきってから元の画角に戻るまでの秒数")]
        [SerializeField] private float fovKickReturnTime = 1.2f;

        /// <summary>今の段階（0 始まり）。</summary>
        public int CurrentStage { get; private set; }

        /// <summary>段階が変わったときに呼ばれる。引数は新しい段階。</summary>
        public event Action<int> StageChanged;

        private Transform rig;
        private Vector3 basePosition;
        private Quaternion baseRotation;
        private Vector3 baseLookPoint;
        private float baseDistance;
        private float distanceScale;
        private float distanceVelocity;
        private Vector3 followOffset;
        private Vector3 followVelocity;
        private Vector3 aliveOffset;
        private Vector3 aliveVelocity;
        private float baseFov;
        private float fovKickStart = -1f;
        private bool ready;

        // ---- 自動で付ける ----

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterAutoAttach()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        /// <summary>
        /// sceneLoaded は Awake のあと・Start の前に来る。試合前の演出は RallyManager.Start の中でカメラを動かし始めるので、
        /// それより前（ここで AddComponent したときの Awake）にシーンに置いた位置を覚えておける。
        /// </summary>
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            var rally = FindFirstObjectByType<RallyManager>();
            if (rally == null || FindFirstObjectByType<RallyCamera>(FindObjectsInactive.Include) != null) return;
            rally.gameObject.AddComponent<RallyCamera>();
        }

        // ---- 準備 ----

        private void Awake()
        {
            if (manager == null) manager = FindFirstObjectByType<RallyManager>();
            if (targetCamera == null) targetCamera = Camera.main;
            if (center == null)
            {
                var formation = FindFirstObjectByType<DiamondFormation>();
                if (formation != null) center = formation.transform;
            }
            if (targetCamera == null || manager == null)
            {
                enabled = false;
                return;
            }
            SetupRig();
        }

        /// <summary>カメラをリグの子にする。シーンに置いた位置・向きがそのまま基準（試合のカメラ）になる。</summary>
        private void SetupRig()
        {
            var cam = targetCamera.transform;
            basePosition = cam.position;
            baseRotation = cam.rotation;
            baseFov = targetCamera.fieldOfView;

            rig = new GameObject("RallyCameraRig").transform;
            rig.SetParent(cam.parent, false);
            rig.SetPositionAndRotation(basePosition, baseRotation);
            cam.SetParent(rig, true);
            cam.localPosition = Vector3.zero;
            cam.localRotation = Quaternion.identity;

            // 試合のカメラが見ている点（中央の高さの地面）と、そこまでの距離
            var forward = baseRotation * Vector3.forward;
            float groundY = CenterPosition.y;
            if (forward.y < -0.01f && basePosition.y > groundY)
            {
                baseDistance = (basePosition.y - groundY) / -forward.y;
            }
            else
            {
                baseDistance = Mathf.Max(1f, Vector3.Distance(basePosition, CenterPosition));
            }
            baseLookPoint = basePosition + forward * baseDistance;

            CurrentStage = 0;
            distanceScale = 1f;
            ready = true;
        }

        private void OnDestroy()
        {
            if (rig == null || targetCamera == null) return;
            // 外すときは元の親・位置に戻す
            var cam = targetCamera.transform;
            if (cam.parent == rig) cam.SetParent(rig.parent, true);
            Destroy(rig.gameObject);
        }

        // ---- 毎フレーム ----

        private void LateUpdate()
        {
            if (!ready || rig == null) return;
            // 試合前の演出の間はそちらに任せる。終わったときは基準の位置に着地しているので、そこから寄っていく
            if (manager.IsPlayingIntro)
            {
                SnapToBase();
                return;
            }
            // 難易度が決まるまで（テスト用ウィンドウで待っている間）は基準の位置のまま
            if (manager.Difficulty == null) return;

            UpdateStage(manager.SpeedRatio);
            var stage = stages.Length > 0 ? stages[CurrentStage] : new Stage(0f, 1f, 0f);
            float dt = Time.unscaledDeltaTime;

            // 生き残っている人数と、その人たちの真ん中
            int alive = CountAlive(out var aliveCenter);

            // 距離：段階ごとの倍率 × 生存人数の倍率へ滑らかに寄せる（ヒットストップ中も止まらないよう実時間で動かす）
            float aliveScale = alive <= 2 ? twoAliveScale : alive == 3 ? threeAliveScale : 1f;
            distanceScale = Mathf.SmoothDamp(distanceScale, stage.distanceScale * aliveScale, ref distanceVelocity, zoomSmoothTime, Mathf.Infinity, dt);

            // 注視点①：生き残っている人たちの真ん中へ寄せる（隣り合った 2 人が残ったときなどに片寄らないように）
            var desiredAlive = aliveCenter - CenterPosition;
            desiredAlive.y = 0f;
            desiredAlive *= aliveCenterFollow;
            aliveOffset = Vector3.SmoothDamp(aliveOffset, desiredAlive, ref aliveVelocity, aliveCenterSmoothTime, Mathf.Infinity, dt);

            // 注視点②：寄っている段階だけ、そこから爆弾の方へ少し寄せる
            var desiredOffset = Vector3.zero;
            var bomb = manager.Bomb;
            if (stage.follow > 0f && manager.IsInPlay && bomb != null && bomb.gameObject.activeInHierarchy)
            {
                desiredOffset = bomb.transform.position - (CenterPosition + aliveOffset);
                desiredOffset.y = 0f;
                desiredOffset = Vector3.ClampMagnitude(desiredOffset * stage.follow, maxFollowOffset);
            }
            followOffset = Vector3.SmoothDamp(followOffset, desiredOffset, ref followVelocity, followSmoothTime, Mathf.Infinity, dt);

            var forward = baseRotation * Vector3.forward;
            var look = baseLookPoint + aliveOffset + followOffset;
            rig.SetPositionAndRotation(look - forward * baseDistance * distanceScale, baseRotation);

            UpdateFovKick();
        }

        /// <summary>生き残っている人数と、その人たちの真ん中。誰も残っていなければ（引き分け）ステージ中央。</summary>
        private int CountAlive(out Vector3 middle)
        {
            middle = CenterPosition;
            var characters = manager.Characters;
            if (characters == null) return 4;
            int count = 0;
            var sum = Vector3.zero;
            foreach (var c in characters)
            {
                if (c == null || !c.IsAlive) continue;
                sum += c.transform.position;
                count++;
            }
            if (count > 0) middle = sum / count;
            return count == 0 ? characters.Count : count;
        }

        /// <summary>速さの度合いから段階を決める。上がるときはすぐ、下がるときは境目より少し下がってから。</summary>
        private void UpdateStage(float speedRatio)
        {
            int next = 0;
            for (int i = stages.Length - 1; i > 0; i--)
            {
                float threshold = stages[i].minSpeedRatio;
                if (i <= CurrentStage) threshold -= hysteresis;
                if (speedRatio >= threshold)
                {
                    next = i;
                    break;
                }
            }
            // サーブで最初の速さに戻ったときは、余裕に関係なく一番寄りに戻す
            if (speedRatio <= 0f) next = 0;
            if (next == CurrentStage) return;

            if (next > CurrentStage && stageUpFovKick > 0f) RestartFovKick();
            CurrentStage = next;
            StageChanged?.Invoke(next);
        }

        /// <summary>
        /// 画角を広げる演出を始める。戻っている途中でまた段階が上がったときは、今の広がりから続けて広げる
        /// （最初からやり直すと画角が一瞬で元に戻ってしまう）。
        /// </summary>
        private void RestartFovKick()
        {
            float now = Time.unscaledTime;
            float current = stageUpFovKick > 0f ? Mathf.Clamp01((targetCamera.fieldOfView - baseFov) / stageUpFovKick) : 0f;
            if (fovKickStart < 0f || current <= 0f)
            {
                fovKickStart = now;
                return;
            }
            // SmoothStep(0, 1, x) = current となる x を二分法で探し、広がる途中のその位置から再開する
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 12; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Mathf.SmoothStep(0f, 1f, mid) < current) lo = mid;
                else hi = mid;
            }
            fovKickStart = now - Mathf.Max(0.01f, fovKickRiseTime) * lo;
        }

        /// <summary>段階が上がったとき、少しずつ画角を広げてからゆっくり戻し、引いていく広がりを足す。</summary>
        private void UpdateFovKick()
        {
            if (fovKickStart < 0f) return;
            float elapsed = Time.unscaledTime - fovKickStart;
            float rise = Mathf.Max(0.01f, fovKickRiseTime);
            float back = Mathf.Max(0.01f, fovKickReturnTime);
            if (elapsed >= rise + back)
            {
                targetCamera.fieldOfView = baseFov;
                fovKickStart = -1f;
                return;
            }
            // 広がり始めも戻り終わりもなめらかにして、変化の切り替わりを感じさせない
            float k = elapsed < rise
                ? Mathf.SmoothStep(0f, 1f, elapsed / rise)
                : 1f - Mathf.SmoothStep(0f, 1f, (elapsed - rise) / back);
            targetCamera.fieldOfView = baseFov + stageUpFovKick * k;
        }

        /// <summary>演出中はリグを基準の位置に置いておき、演出が終わったら一番寄りへ向けて動き出せるようにする。</summary>
        private void SnapToBase()
        {
            rig.SetPositionAndRotation(basePosition, baseRotation);
            CurrentStage = 0;
            distanceScale = 1f;
            distanceVelocity = 0f;
            followOffset = Vector3.zero;
            followVelocity = Vector3.zero;
            aliveOffset = Vector3.zero;
            aliveVelocity = Vector3.zero;
            fovKickStart = -1f;
        }

        private Vector3 CenterPosition => center != null ? center.position : Vector3.zero;
    }
}
