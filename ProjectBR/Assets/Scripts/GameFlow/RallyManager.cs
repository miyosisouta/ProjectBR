using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Random = UnityEngine.Random;

namespace BomberRally
{
    /// <summary>
    /// ラリーの進行役。爆弾の行き先・打ち返し判定・脱落・順位・勝敗を管理する。
    /// 入力は直接読まず、各キャラクターの HitRequested だけを受け取る。
    /// AutoStart を切ると、StartGame が呼ばれるまで待ち、終わったら GameFinished で知らせる。
    /// </summary>
    public class RallyManager : MonoBehaviour
    {
        private enum State
        {
            Idle,
            Intro,
            Serving,
            Flying,
            Exploded,
            GameOver,
        }

        [Header("参照")]
        [SerializeField] private DiamondFormation formation;
        [SerializeField] private RallyCharacter[] characters = new RallyCharacter[4];
        [SerializeField] private Bomb bomb;
        [Tooltip("未設定なら同じ GameObject に付ける")]
        [SerializeField] private HitEffect hitEffect;
        [Tooltip("未設定なら同じ GameObject に付ける")]
        [SerializeField] private ExplosionEffect explosionEffect;

        [Header("判定")]
        [Tooltip("早押しした後に入力を受け付けない秒数（連打対策）")]
        [SerializeField] private float tooEarlyLockout = 0.4f;

        [Header("爆弾の速さ（最初・最速の速さは難易度設定にある）")]
        [Tooltip("打ち返すたびに飛行時間に掛ける倍率")]
        [SerializeField] private float speedUpPerHit = 0.94f;
        [Tooltip("スマッシュのときに追加で掛ける倍率")]
        [SerializeField] private float smashMultiplier = 0.75f;

        [Header("間")]
        [SerializeField] private float serveDelay = 1.0f;
        [SerializeField] private float afterExplosionDelay = 1.5f;
        [Tooltip("勝敗が決まってから GameFinished を知らせるまでの秒数（勝ちポーズを見せる間）")]
        [SerializeField] private float afterGameOverDelay = 2.0f;

        private State state;
        private float stateTimer;
        private float currentFlightTime;
        private RallyCharacter holder;
        private RallyCharacter target;
        private RallyCharacter winner;
        private int rallyCount;
        private string lastJudgement = "";
        private DifficultySettings difficulty;
        private readonly RallyRanking ranking = new RallyRanking();
        private Coroutine introRoutine;

        private HitWindow HitWindow => difficulty.hitWindow;

        /// <summary>false にすると、シーン開始時に始めずに StartGame を待つ。Start より前（Awake）で設定する。</summary>
        public bool AutoStart { get; set; } = true;

        /// <summary>
        /// 試合前の演出（カメラ演出など）。設定されていれば StartGame のあと、最初のサーブの前に流す。
        /// 演出の間はキャラクターが並んだ状態で待ち、爆弾は出さない。
        /// </summary>
        public IRallyIntro Intro { get; set; }

        /// <summary>試合前の演出を流しているか。</summary>
        public bool IsPlayingIntro => state == State.Intro;

        /// <summary>勝敗が決まり、少し間を置いたあとに呼ばれる。引数は勝者（引き分けなら null）。</summary>
        public event Action<RallyCharacter> GameFinished;

        /// <summary>
        /// 誰かの順位が決まったときに呼ばれる（脱落した瞬間・勝者が決まった瞬間）。引数はキャラクターと順位（1 始まり）。
        /// 順位確定時の演出はここにつなぐ。
        /// </summary>
        public event Action<RallyCharacter, int> RankDecided;

        /// <summary>StartGame が呼ばれた直後（最初のサーブより前）に呼ばれる。ステージの読み込みなどに使う。</summary>
        public event Action<DifficultySettings> GameStarted;

        /// <summary>爆弾が爆発した瞬間に呼ばれる。引数は脱落したキャラクターと爆発した位置。ステージの演出はここにつなぐ。</summary>
        public event Action<RallyCharacter, Vector3> BombExploded;

        public int RallyCount => rallyCount;

        /// <summary>ラリーで使っている爆弾。カメラが追いかけるのに使う。</summary>
        public Bomb Bomb => bomb;

        /// <summary>試合に出ている全員（脱落した人も含む）。カメラが生存人数を見るのに使う。</summary>
        public IReadOnlyList<RallyCharacter> Characters => characters;

        /// <summary>今の難易度。StartGame が呼ばれるまでは null。</summary>
        public DifficultySettings Difficulty => difficulty;

        /// <summary>
        /// 今の爆弾の速さの度合い。最初の速さで 0、最速で 1。サーブのたび（脱落者が出たあと）に 0 に戻る。
        /// 爆弾の速さに合わせた演出（観客が怖がるなど）はこれを毎フレーム読めばよい。
        /// </summary>
        public float SpeedRatio => difficulty == null ? 0f : difficulty.SpeedRatio(currentFlightTime);

        /// <summary>試合中か（サーブ〜勝敗が決まるまで）。待機中・試合後は false。時間で変わる演出（空の色など）の時計に使う。</summary>
        public bool IsInPlay => difficulty != null && state != State.Idle && state != State.Intro && state != State.GameOver;

        /// <summary>今の試合の順位。試合が終わった後の結果は RallyRanking.Last でも読める。</summary>
        public RallyRanking Ranking => ranking;

        private void Start()
        {
            if (hitEffect == null) hitEffect = GetComponent<HitEffect>();
            if (hitEffect == null) hitEffect = gameObject.AddComponent<HitEffect>();
            if (explosionEffect == null) explosionEffect = GetComponent<ExplosionEffect>();
            if (explosionEffect == null) explosionEffect = gameObject.AddComponent<ExplosionEffect>();

            // 人数選択画面から来たときは、前から選んだ人数ぶんを人間、残りを CPU にする
            if (GameSetup.HasSelection)
            {
                for (int i = 0; i < characters.Length; i++)
                {
                    characters[i].SetControlType(i < GameSetup.HumanPlayerCount, i);
                }
            }

            for (int i = 0; i < characters.Length; i++)
            {
                characters[i].Setup(i, characters);
                characters[i].HitRequested += OnHitRequested;
            }

            if (AutoStart)
            {
                StartGame(DifficultySettings.Load(DifficultySettings.Selected));
            }
            else
            {
                formation.Arrange(characters);
                bomb.gameObject.SetActive(false);
            }
        }

        /// <summary>指定の難易度で最初から始める。</summary>
        public void StartGame(DifficultySettings settings)
        {
            if (introRoutine != null)
            {
                StopCoroutine(introRoutine);
                introRoutine = null;
                Intro?.Cancel();
            }

            difficulty = settings;
            // 演出の間に「最速」扱いにならないよう、最初の速さにしておく
            currentFlightTime = settings.initialFlightTime;
            GameStarted?.Invoke(settings);

            if (Intro != null && Intro.ShouldPlay(settings))
            {
                introRoutine = StartCoroutine(PlayIntroThenStart());
                return;
            }
            StartRound();
        }

        private IEnumerator PlayIntroThenStart()
        {
            foreach (var c in characters) c.ResetForRound();
            formation.Arrange(characters);
            bomb.gameObject.SetActive(false);
            lastJudgement = "";
            rallyCount = 0;
            SetState(State.Intro, 0f);

            yield return Intro.Play(difficulty);

            introRoutine = null;
            StartRound();
        }

        private void OnDestroy()
        {
            foreach (var c in characters)
            {
                if (c != null) c.HitRequested -= OnHitRequested;
            }
        }

        private void StartRound()
        {
            lastJudgement = "";
            foreach (var c in characters) c.ResetForRound();
            ranking.Reset(characters.Length);
            formation.Arrange(characters);
            winner = null;
            BeginServe(characters[Random.Range(0, characters.Length)]);
        }

        private void BeginServe(RallyCharacter server)
        {
            holder = server;
            target = null;
            rallyCount = 0;
            currentFlightTime = difficulty.initialFlightTime;
            bomb.PlaceAt(server.HitPoint);
            SetState(State.Serving, serveDelay);
        }

        private void Update()
        {
            switch (state)
            {
                case State.Serving:
                    if (Time.time >= stateTimer) SendBomb(holder, currentFlightTime);
                    break;

                case State.Flying:
                    if (Time.time > bomb.ArrivalTime + HitWindow.late) ExplodeOn(target);
                    break;

                case State.Exploded:
                    if (Time.time >= stateTimer) BeginServe(PickRandom(AliveCharacters()));
                    break;

                case State.GameOver:
                    // 知らせる先があればそちらに任せる。なければ R でもう一度
                    if (GameFinished != null)
                    {
                        if (Time.time < stateTimer) break;
                        SetState(State.Idle, 0f);
                        GameFinished.Invoke(winner);
                        break;
                    }
                    var keyboard = Keyboard.current;
                    if (keyboard != null && keyboard.rKey.wasPressedThisFrame) StartRound();
                    break;
            }
        }

        private void OnHitRequested(RallyCharacter character, HitDirection direction)
        {
            if (state != State.Flying || character != target) return;
            if (Time.time < character.LockedUntil) return;

            var result = HitWindow.Judge(Time.time - bomb.ArrivalTime);
            if (result == HitResult.TooEarly)
            {
                character.LockedUntil = Time.time + tooEarlyLockout;
                lastJudgement = $"{character.DisplayName}: 早すぎ";
                return;
            }

            rallyCount++;
            float minFlightTime = difficulty.minFlightTime;
            currentFlightTime = Mathf.Max(minFlightTime, currentFlightTime * speedUpPerHit);
            bool smash = result == HitResult.Perfect;
            float flightTime = currentFlightTime;
            if (smash) flightTime = Mathf.Max(minFlightTime, flightTime * smashMultiplier);
            lastJudgement = $"{character.DisplayName}: {(smash ? "スマッシュ!" : "ナイス")}";
            SendBomb(character, flightTime, direction, smash);
            if (target != null)
            {
                // 振り方は打ち返す相手が決まってから選ぶ（構えは少しの間そのまま残る）
                var side = character.ChooseSwing(target.HitPoint);
                character.PlayHit(smash, side);
                character.AimPanAt(target.HitPoint, side);
                hitEffect.Play(character.HitPoint, target.HitPoint, smash);
            }
        }

        private void SendBomb(RallyCharacter from, float flightTime, HitDirection direction = HitDirection.None, bool smash = false)
        {
            holder = from;
            target = PickTarget(from, direction);
            if (target == null)
            {
                EndGame(from);
                return;
            }

            from.ReleaseStance();
            target.TakeStance(from.transform.position);
            bomb.Launch(from.HitPoint, target.HitPoint, flightTime, smash);
            target.Controller.OnBombIncoming(bomb.ArrivalTime, flightTime, difficulty);
            SetState(State.Flying, 0f);
        }

        private void ExplodeOn(RallyCharacter victim)
        {
            explosionEffect.Play(bomb.transform.position, victim.transform.position.y);
            var explodedAt = bomb.transform.position;
            bomb.Explode();
            victim.Eliminate();
            BombExploded?.Invoke(victim, explodedAt);
            int rank = ranking.RecordElimination(victim);
            lastJudgement = $"{victim.DisplayName}: アウト! ({rank}位)";
            RankDecided?.Invoke(victim, rank);

            var alive = AliveCharacters();
            if (alive.Count <= 1)
            {
                EndGame(alive.Count == 1 ? alive[0] : null);
                return;
            }
            SetState(State.Exploded, afterExplosionDelay);
        }

        private void EndGame(RallyCharacter champion)
        {
            winner = champion;
            if (champion != null)
            {
                champion.PlayVictory();
                RankDecided?.Invoke(champion, ranking.RecordWinner(champion));
            }
            SetState(State.GameOver, afterGameOverDelay);
        }

        private void SetState(State next, float delay)
        {
            state = next;
            stateTimer = Time.time + delay;
        }

        /// <summary>指定方向の相手。方向指定なし・その相手が脱落済みならランダム。</summary>
        private RallyCharacter PickTarget(RallyCharacter from, HitDirection direction)
        {
            int slot = DiamondFormation.GetSlotInDirection(from.Index, direction);
            if (slot >= 0 && slot < characters.Length && characters[slot].IsAlive && characters[slot] != from)
            {
                return characters[slot];
            }
            return PickRandom(AliveCharacters(exclude: from));
        }

        private List<RallyCharacter> AliveCharacters(RallyCharacter exclude = null)
        {
            var list = new List<RallyCharacter>();
            foreach (var c in characters)
            {
                if (c.IsAlive && c != exclude) list.Add(c);
            }
            return list;
        }

        private static RallyCharacter PickRandom(List<RallyCharacter> list)
        {
            return list.Count == 0 ? null : list[Random.Range(0, list.Count)];
        }

        // HUD ができるまでの確認用表示
        private void OnGUI()
        {
            if (difficulty == null || state == State.Intro) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 22 };
            GUILayout.BeginArea(new Rect(16, 16, 600, 480));
            GUILayout.Label($"難易度: {difficulty.displayName}", style);
            GUILayout.Label($"ラリー: {rallyCount}   飛行時間: {currentFlightTime:F2}s", style);
            GUILayout.Label(lastJudgement, style);
            if (state == State.GameOver)
            {
                foreach (var entry in ranking.GetEntries())
                {
                    GUILayout.Label(entry.ToDisplayString(), style);
                }
                if (GameFinished == null) GUILayout.Label("R でもう一度", style);
            }
            GUILayout.EndArea();
        }
    }
}
