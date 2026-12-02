using System.Collections;

namespace BomberRally
{
    /// <summary>
    /// 試合前（最初のサーブの前）に流す演出。RallyManager.Intro に設定すると、StartGame のあとに Play が流れ、終わってからサーブが始まる。
    /// </summary>
    public interface IRallyIntro
    {
        /// <summary>この試合で演出を流すか。</summary>
        bool ShouldPlay(DifficultySettings settings);

        /// <summary>演出を流す。終わるまで yield し続ける。RallyManager のコルーチンの中で動く。</summary>
        IEnumerator Play(DifficultySettings settings);

        /// <summary>演出の途中で試合がやり直されたときに呼ばれる。カメラなどを元に戻す。</summary>
        void Cancel();
    }
}
