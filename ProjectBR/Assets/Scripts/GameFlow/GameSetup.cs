namespace BomberRally
{
    /// <summary>
    /// タイトルの次の設定画面で選んだ内容。シーンをまたいで覚えておく。
    /// 難易度は DifficultySettings.Selected に入れる（既存の読み込み処理をそのまま使うため）。
    /// </summary>
    public static class GameSetup
    {
        public const int MinPlayers = 1;
        public const int MaxPlayers = 4;

        /// <summary>
        /// 遊ぶ人間の人数。残りは CPU になる。
        /// 0 は「まだ選んでいない」で、ラリーのシーンに置いてある操作役をそのまま使う
        /// （ラリーのシーンを直接 Play して確認するとき用）。
        /// </summary>
        public static int HumanPlayerCount { get; set; }

        public static bool HasSelection => HumanPlayerCount >= MinPlayers;
    }
}
