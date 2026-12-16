using System;
using UnityEngine;

namespace BomberRally
{
    public enum Stance
    {
        Neutral,
        Left,
        Right,
    }

    /// <summary>右手で打つときの振り方。フォアは右から左へ、バックは左から右へ振る。</summary>
    public enum SwingSide
    {
        Forehand,
        Backhand,
    }

    /// <summary>
    /// ラリーに参加する 1 体分のキャラクター。操作役（IHitController）は同じ GameObject に付ける。
    /// </summary>
    public class RallyCharacter : MonoBehaviour
    {
        [SerializeField] private string displayName = "Player";
        [Tooltip("爆弾を打つ・受ける高さ")]
        [SerializeField] private float hitPointHeight = 1f;

        [Header("構え")]
        [Tooltip("左右に構えるときに体をひねる角度")]
        [SerializeField] private float stanceAngle = 45f;
        [Tooltip("正面からこの角度以内に飛んでくるときは正面で構える")]
        [SerializeField] private float neutralThreshold = 15f;
        [Tooltip("向きを変える速さ（度/秒）")]
        [SerializeField] private float turnSpeed = 900f;
        [Tooltip("打ち返した後、正面に戻るまで構えを保つ秒数")]
        [SerializeField] private float stanceHoldAfterHit = 0.4f;

        public string DisplayName => displayName;
        public int Index { get; private set; }
        public bool IsAlive { get; private set; } = true;
        public IHitController Controller { get; private set; }
        public bool IsHuman => Controller is HumanHitController;
        public CharacterAnimator Animator { get; private set; }
        public FryingPanAim PanAim { get; private set; }
        public Vector3 HitPoint => transform.position + Vector3.up * hitPointHeight;
        public Stance Stance { get; private set; }

        private RallyCharacter[] roster = new RallyCharacter[0];
        private Quaternion homeRotation = Quaternion.identity;
        private Quaternion targetRotation = Quaternion.identity;
        private float stanceReleaseTime = -1f;

        /// <summary>空振りなどで入力を受け付けない時間の終わり</summary>
        public float LockedUntil { get; set; }

        public event Action<RallyCharacter, HitDirection> HitRequested;

        /// <param name="roster">位置番号順に並んだ参加者全員（自分を含む）</param>
        public void Setup(int index, RallyCharacter[] roster)
        {
            Index = index;
            this.roster = roster;
            Animator = GetComponent<CharacterAnimator>();
            PanAim = GetComponent<FryingPanAim>();
            Controller = GetComponent<IHitController>();
            if (Controller == null)
            {
                Debug.LogWarning($"{name} に IHitController がないため CPU を付けます", this);
                Controller = gameObject.AddComponent<CpuHitController>();
            }
            Controller.Initialize(this);
        }

        /// <summary>
        /// 操作役を人間か CPU に付け替える。Setup より前に呼ぶ。
        /// 既に望みの操作役が付いていれば、シーンで設定したキー割り当てをそのまま使う。
        /// </summary>
        /// <param name="playerIndex">人間にするとき、キーとゲームパッドを決めるプレイヤー番号（0 始まり）</param>
        public void SetControlType(bool human, int playerIndex)
        {
            var current = GetComponent<IHitController>();
            if (current != null && human == (current is HumanHitController)) return;

            // Setup がすぐ GetComponent するので、次のフレームを待たずに消す
            if (current is Component old) DestroyImmediate(old);

            if (human) gameObject.AddComponent<HumanHitController>().ConfigureForPlayer(playerIndex);
            else gameObject.AddComponent<CpuHitController>();
        }

        public void RequestHit(HitDirection direction) => HitRequested?.Invoke(this, direction);

        /// <summary>自分から見て direction 側にいる相手。いなければ null。</summary>
        public RallyCharacter GetRivalInDirection(HitDirection direction)
        {
            int slot = DiamondFormation.GetSlotInDirection(Index, direction);
            if (slot < 0 || slot >= roster.Length || roster[slot] == this) return null;
            return roster[slot];
        }

        /// <summary>立ち位置で正面とする方向（ふつうはステージ中央）を決め、すぐにその向きにする。</summary>
        public void SetHome(Vector3 lookAt)
        {
            var dir = lookAt - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f) homeRotation = Quaternion.LookRotation(dir);
            Stance = Stance.Neutral;
            targetRotation = homeRotation;
            transform.rotation = homeRotation;
            stanceReleaseTime = -1f;
        }

        /// <summary>爆弾が飛んでくる位置に合わせて左右の構えを切り替える。</summary>
        public void TakeStance(Vector3 source)
        {
            var dir = source - transform.position;
            dir.y = 0f;
            float angle = Vector3.SignedAngle(homeRotation * Vector3.forward, dir, Vector3.up);

            if (Mathf.Abs(angle) <= neutralThreshold) Stance = Stance.Neutral;
            else Stance = angle < 0f ? Stance.Left : Stance.Right;
            targetRotation = homeRotation * Quaternion.Euler(0f, StanceYaw(Stance), 0f);
            stanceReleaseTime = -1f;
        }

        /// <summary>打ち返した後、少し構えを保ってから正面に戻る。</summary>
        public void ReleaseStance()
        {
            stanceReleaseTime = Time.time + stanceHoldAfterHit;
        }

        private float StanceYaw(Stance stance)
        {
            switch (stance)
            {
                case Stance.Left: return -stanceAngle;
                case Stance.Right: return stanceAngle;
                default: return 0f;
            }
        }

        private void Update()
        {
            if (!IsAlive) return;
            if (stanceReleaseTime >= 0f && Time.time >= stanceReleaseTime)
            {
                stanceReleaseTime = -1f;
                Stance = Stance.Neutral;
                targetRotation = homeRotation;
            }
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, turnSpeed * Time.deltaTime);
        }

        /// <summary>
        /// 振り方を決める。左から来た球はバック、右から来た球はフォア。
        /// 正面から来た球は打ち返す先で決め、左へはフォア、右へはバック、正面へはランダム。
        /// </summary>
        public SwingSide ChooseSwing(Vector3 hitTarget)
        {
            switch (Stance)
            {
                case Stance.Left: return SwingSide.Backhand;
                case Stance.Right: return SwingSide.Forehand;
            }

            var dir = hitTarget - transform.position;
            dir.y = 0f;
            float angle = Vector3.SignedAngle(homeRotation * Vector3.forward, dir, Vector3.up);
            if (angle < -neutralThreshold) return SwingSide.Forehand;
            if (angle > neutralThreshold) return SwingSide.Backhand;
            return UnityEngine.Random.value < 0.5f ? SwingSide.Forehand : SwingSide.Backhand;
        }

        public void PlayHit(bool smash, SwingSide side)
        {
            if (Animator != null) Animator.PlayHit(smash, side);
        }

        /// <summary>持っているフライパンの面を打ち返す相手の方へ向ける。</summary>
        public void AimPanAt(Vector3 target, SwingSide side)
        {
            if (PanAim != null) PanAim.AimAt(target, side);
        }

        public void PlayVictory()
        {
            if (Animator != null) Animator.PlayVictory();
        }

        public void Eliminate()
        {
            IsAlive = false;
            // モーションがなければ仮モデルなので消す
            if (Animator != null) Animator.PlayDie();
            else gameObject.SetActive(false);
        }

        public void ResetForRound()
        {
            IsAlive = true;
            LockedUntil = 0f;
            gameObject.SetActive(true);
            Controller?.ResetState();
            if (PanAim != null) PanAim.ResetAim();
            if (Animator != null) Animator.PlayIdle();
        }
    }
}
