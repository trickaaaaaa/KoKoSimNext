using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 画面フロー（設計書06 §4）。ナビバーのクリックで画面を切り替える軽量ルーター。
    /// 切替は各画面 GameObject の SetActive で行う（＝パネルには常に1画面の UIDocument ツリーだけが載る）。
    /// 複数 UIDocument が同一 PanelSettings に同居すると描画競合でパネルごと表示されなくなるため、
    /// display 切替ではなく SetActive で確実に1ツリーに保つ。各画面が自前のナビ（該当項目ハイライト済み）を持つ。
    /// </summary>
    public sealed class ScreenRouter : MonoBehaviour
    {
        // ナビ項目 name → 画面 GameObject 名。未マップの項目（キャリア・記録…）はクリックしても無反応。
        // MatchScreen: 試合はカレンダー進行（週送り）から遷移する設計のため、ナビの「試合」タブは撤去済み
        // （設計書06 §3.4: ハブ＆スポークのスポーク＝遷移先画面）。ここに残すのは休眠画面として
        // 起動時に確実に SetActive(false) にするためだけ（外すと描画競合でパネルが消える）。nav-match の
        // UI要素はどの画面にも無いので、配線ループでは no-op になりクリック導線は生じない。
        private static readonly (string Nav, string Go)[] Map =
        {
            ("nav-home", "HomeDashboard"),
            ("nav-players", "PlayerList"),
            ("nav-member", "MemberSetting"),
            ("nav-team", "TeamSetting"),
            ("nav-training", "TrainingPlan"),
            ("nav-practice", "PracticeMatch"),
            ("nav-match", "MatchScreen"),
            ("nav-tournament", "TournamentPreview"),
            ("nav-scout", "ScoutScreen"),
            ("nav-management", "ManagementScreen"),
            // 旧「監督」タブ（nav-manager / ManagerScreen）は issue #586 でキャリアへ統合し廃止した。
            // 監督メタ（指導力・采配・育成眼・名声・信頼度）はこの画面が持つ。
            ("nav-career", "CareerScreen"),
            // 記録タブ（issue #600）。主語は学校＝年度別の大会結果と校歴代の個人記録。
            ("nav-records", "RecordsScreen"),
            ("nav-system", "SaveSlots"),
        };

        // タブに現れない従属画面（試合前スタメン設定など）。ナビ項目は持たないが Show 対象＋
        // 起動時 SetActive(false) 管理に含める。LineupSetting は大会の試合開始フローからのみ遷移する。
        // MatchPreview は試合開始フロー（スタメンOK→対戦カード→試合開始）の中継画面。「試合開始」はこの画面に
        // 留まったまま準備し（issue #325）、完了で直接 MatchLive へ渡す（ホームは中継しない）。
        // MatchLive は試合開始フロー（対戦カード→ライブ観戦）からのみ遷移する実試合の2D俯瞰観戦画面。
        // MatchResult はその出口（ライブ観戦の終局で自動遷移するボックススコア画面。閉じるとホームへ戻る）。
        // PlayerDetail はマスターディテール化（issue #131）で独立画面ではなくなった
        // （PlayerList と同一 GameObject・同一 UIDocument に同居）。
        // TitleScreen は起動直後の入口（issue #482）。ホームのメニュー「タイトルへ戻る」（issue #509）が
        // 唯一の戻り先として遷移してくるため、ExtraScreens 止まりでよい（タブは持たない）。
        // SaveSlots はタブ（システム）を持つので Map 側にある。タイトルの「つづきから」（issue #508）と
        // ホームのメニュー「セーブ」（issue #509）からも同じ画面を開く＝入口3種を SaveSlots.Entry で分岐する
        // （SaveSlotsController 参照）。
        // StartStrengthSelect は体験版だけ、タイトルの「はじめから」の次に出す始めるときの強さの選択画面（issue #2288）。選ぶと PrefectureSelect へ進む。
        // PrefectureSelect はタイトルの「はじめから」から来る日本地図の県選択画面（issue #1410）。選ぶと NewGameSetup へ進む。
        // NewGameSetup は県選択画面からのみ来る新設校の作成画面（issue #585）。
        // タブは持たず、確定するとホームへ渡して二度と戻らない＝ExtraScreens 止まりでよい。
        // DebugMatchSetup はタイトルの「デバッグ試合」（開発用ビルドだけ）から来る（issue #905）。
        // DebugStartSetup はタイトルの「デバッグ開始」（開発用ビルドだけ）から来る。大会の場面の直前から始める（issue #2039）。
        // PlayerAnalytics は選手詳細（PlayerList の右ペイン）から入る別画面「選手分析」
        // （設計書24 §14・issue #1959／親 #1913 オーナー決定・案B）。タブを持たず、戻る導線は
        // 画面専用のヘッダー（「選手詳細へ戻る」）だけ＝タブで光らせるナビ項目が無い。
        private static readonly string[] ExtraScreens =
            { "LineupSetting", "TeamStrength", "MatchPreview", "MatchLive", "MatchResult", "TitleScreen",
              "StartStrengthSelect", "PrefectureSelect", "NewGameSetup", "DebugMatchSetup", "DebugStartSetup", "PlayerAnalytics" };

        // 起動時の既定画面（issue #482 でタイトルへ差し替え）。ホームは「はじめから／つづきから」の後に出す。
        private const string DefaultScreen = "TitleScreen";

        // 主将指名モーダル／大会開幕バナーの提示先＝ハブ画面。**起動時の既定画面とは別物**。
        // 元は両方とも "HomeDashboard" で DefaultScreen 1本だったが、issue #482 で起動時の入口を
        // タイトルへ差し替えたときに回送先まで巻き込まれ、大会開幕週にホーム以外のタブで週を進めると
        // タイトルへ飛ばされていた（例外は出ないので気づけない）。さらに SaveSlots は下の
        // WeekAdvancers に入っているため、タイトルの「つづきから」を押しても1フレームで
        // タイトルへ弾き返され、押しても無反応にしか見えなかった。定数を用途ごとに分ける。
        private const string HomeScreen = "HomeDashboard";

        /// <summary>
        /// 新チームの背番号決定（issue #954・案C）の画面。主将指名の確定後にここへ直行し、確定するまで
        /// 他の画面へ出られない（<see cref="UniformNumberService.Pending"/> の間、ナビの遷移を握りつぶす）。
        /// </summary>
        public const string UniformNumberScreen = "MemberSetting";

        // ホーム以外で「今週を進める」を持つ画面。ここで引退週／大会開幕週に入ったら、主将指名モーダル／
        // 開幕バナーの演出をホームで出すため回送する（issue #134: 全タブに advance を配線したので選手/メンバーも含む）。
        private static readonly string[] WeekAdvancers =
            { "TrainingPlan", "TournamentPreview", "PracticeMatch", "PlayerList", "MemberSetting", "CareerScreen",
              "RecordsScreen", "ManagementScreen", "TeamSetting", "SaveSlots", "ScoutScreen", "TeamStrength", "PlayerAnalytics" };

        /// <summary>プログラム遷移用（試合開始→スタメン設定→ホームなど、ナビを介さない画面切替）。</summary>
        public static ScreenRouter Instance { get; private set; }

        private readonly Dictionary<string, GameObject> _screens = new Dictionary<string, GameObject>();

        // ナビクリックで即 Show せず、次フレームの Update で切り替える遅延先。
        // Show は SetActive で画面GameObjectを付け替えるが、これをクリックの ClickEvent 配信中に
        // 同期実行すると「配信中パネルを SetActive(false) する」ことになり UITK のイベント木が壊れて
        // 全画面が非アクティブ化する（＝盤面が真っ黒に落ちる）。遅延させて配信外で切り替える。
        // 累積登録された複数ハンドラも同じ文字列を代入するだけになり無害化される。
        private string _pending;

        // 現在アクティブな画面 GameObject 名（回送の判定に使う）。
        private string _current;

        /// <summary>現在アクティブな画面 GameObject 名（デバッグのスクショ・状態ダンプ用。読み取り専用）。</summary>
        public string CurrentScreen => _current;

        private void Awake() => Instance = this;

        // 遅延した画面切替をイベント配信外（次フレーム）で処理する。
        private void Update()
        {
            // バックグラウンド Task（試合後の大会処理）の完了をメインスレッドで反映する（issue #138）。
            // ブラウザ版は裏の仕事をスレッドで回せないので、コマごとに少しずつ回す（#1588。スレッド版は何もしない）。
            BackgroundWork.Pump();
            MainThreadDispatcher.Drain();
            BackgroundGameOp.CheckStall();   // 戻らない裏処理の見張り（Q30・ログは1度だけ）
            LoadingJob.Tick();               // 待つしかない操作の手順を1コマ進める（ポップアップを出したまま）

            // 新チーム発足（夏の3年引退の翌週）の主将指名／夏・秋の大会開幕バナー／監督オファー（設計書04 §1.3）は、
            // どの画面で週を進めてもホームで出す（導線を1箇所に集約する, 設計書09 §8 / issue #134）。回送元は
            // 「週を進められる画面」だけに限る（試合中フローの画面から引き剥がさない）。各 Pending はホームが
            // 該当のモーダル/オファー画面を出して下ろす。
            if (_pending == null
                && (NewTeamService.Pending || GameSession.Current.BannerPending || ManagerTransferService.Pending
                    || ScoutService.NavigatePending || ContractRenewalService.Pending)
                && System.Array.IndexOf(WeekAdvancers, _current) >= 0)
                _pending = HomeScreen;

            // 新チームの背番号決定待ち（issue #954）: 主将指名が済んでいれば、ホーム・週を進められる画面から
            // メンバー設定画面へ直行させ、確定するまでそこから出さない（ナビのクリックを握りつぶす）。
            // 主将指名がまだなら先にホームで指名させる（上の回送が先）。
            if (UniformNumberService.Pending && !NewTeamService.Pending)
            {
                if (_current == UniformNumberScreen)
                {
                    if (_pending != null && _pending != UniformNumberScreen) _pending = null;
                }
                else if (_pending == null
                         && (_current == HomeScreen || System.Array.IndexOf(WeekAdvancers, _current) >= 0))
                    _pending = UniformNumberScreen;
                else if (_pending != null && _pending != UniformNumberScreen
                         && System.Array.IndexOf(WeekAdvancers, _pending) >= 0)
                    _pending = UniformNumberScreen;
            }

            if (_pending == null) return;
            // 入るときに3Dの舞台をその場で組む画面は、先にロードのポップアップを今の画面へ1度描いてから切り替える
            // （組む間は前の画面が止まったまま見えていた）。組み終わったら消す（最低表示時間ぶんは残る）。
            if (HeavyEntryTitle(_pending) is { } title && _heavyEntryFrames < 0)
            {
                LoadingPopup.Show(title, null, immediate: true);
                if (_screens.TryGetValue(_current ?? "", out var cur))
                    LoadingPopup.Refresh(cur.GetComponent<UIDocument>()?.rootVisualElement);
                _heavyEntryFrames = 2;
                return;
            }
            if (_heavyEntryFrames > 0) { _heavyEntryFrames--; return; }
            var target = _pending;
            _pending = null;
            Show(target);
            if (_heavyEntryFrames == 0)
            {
                _heavyEntryFrames = -1;
                LoadingPopup.Hide();
            }
        }

        // 入るときに3Dの舞台を組む画面と、その間のポップアップの見出し。
        private static string HeavyEntryTitle(string screen) => screen switch
        {
            "MatchLive" => "試合準備中",
            "NewGameSetup" => "準備中",
            "TeamSetting" => "準備中",
            _ => null,
        };

        // 重い画面へ切り替える前に待つ残りコマ（-1＝待っていない）。
        private int _heavyEntryFrames = -1;

        private void Start()
        {
            // UITK パネルのスケールを起動時にコードで確定させる（アセット任せにしない）。
            EnforcePanelScale();

            // 画面GameObjectを取得する。非アクティブでも確実に拾う（GameObject.Find はアクティブしか
            // 見つけられないため、起動時にアクティブでない画面が _screens に入らず、そのタブへ切り替えると
            // 「他画面を非アクティブ化 → 目的画面は辞書に無く TryGetValue 失敗 → return」で全画面が
            // 消える＝盤面が真っ黒に落ちる。シーンルートを非アクティブ込みで走査して確実に登録する）。
            foreach (var (_, goName) in Map)
            {
                var go = FindInScene(goName);
                if (go != null) _screens[goName] = go;
            }
            foreach (var goName in ExtraScreens)
            {
                var go = FindInScene(goName);
                if (go != null) _screens[goName] = go;
            }
            Show(DefaultScreen);
        }

        // 非アクティブな GameObject も含めてロード済みシーンから名前で探す（GameObject.Find の代替）。
        private static GameObject FindInScene(string name)
        {
            for (var s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    // 自身と子孫（非アクティブ込み）を走査。
                    var all = root.GetComponentsInChildren<Transform>(true);
                    foreach (var t in all)
                        if (t.gameObject.name == name) return t.gameObject;
                }
            }
            return null;
        }

        /// <summary>
        /// UITK パネルのスケール指定を起動時にコードで確定させる。
        /// PanelSettings アセットの m_ScaleMode はエディタのインポートキャッシュと desync しやすく、
        /// ConstantPhysicalSize のまま読み込まれると scaledPixelsPerPoint が DPI 依存の非整数
        /// （例: Screen.dpi 257 / referenceDpi 96 = 2.68）になり、論理解像度が 1600→約598px に潰れて
        /// ヘッダー等のレイアウトが破綻し文字も滲む。ここで必ず ScaleWithScreenSize / 1600x900 へ揃え、
        /// 決定論的に整数スケール運用（ウィンドウ=参照解像度の整数倍で ppp=1.0/2.0）へ寄せる。
        /// 将来の「画面解像度から最寄り整数倍(1.0/2.0)を選び、余りを余白/レイアウトで吸収」処理も
        /// この一箇所に集約する。全画面が同一 PanelSettings を共有するため1つ設定すれば足りる。
        /// </summary>
        private void EnforcePanelScale()
        {
            foreach (var (_, goName) in Map)
            {
                var go = FindInScene(goName);
                var doc = go != null ? go.GetComponent<UIDocument>() : null;
                var ps = doc != null ? doc.panelSettings : null;
                if (ps == null) continue;
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1600, 900);
                ps.match = 0.5f;
                return;
            }
        }

        /// <summary>
        /// 次フレーム（Update）で画面を切り替える。<see cref="Show"/> や OnEnable の内側から呼んでも
        /// 「Show のネスト（配信中の SetActive 切替）」を避けられる＝全画面非アクティブ落ちを防ぐ。
        /// 例: HomeDashboard.OnEnable（＝別の Show の内側で走る）から MatchLive へ遷移する場合はこれを使う。
        /// </summary>
        public void ShowDeferred(string target) => _pending = target;

        // #208: 画面ごとの背景シム消化ペース。ライブ観戦=停止／試合直前の対戦カード・結果=全開で集中消化／他=通常。
        // ブースト＝静止画面なので並列全開で回し、ロードのポップアップ（LoadingPopup）を出す（MatchPreview＝両校ランク/スタメン表示）。
        private static NationBackgroundSim.SimThrottle ThrottleFor(string screen) => screen switch
        {
            "MatchLive" => NationBackgroundSim.SimThrottle.Paused,
            "MatchPreview" => NationBackgroundSim.SimThrottle.Boost,
            "MatchResult" => NationBackgroundSim.SimThrottle.Boost,
            _ => NationBackgroundSim.SimThrottle.Normal,
        };

        /// <summary>指定画面のみをアクティブにし、そのナビにクリックを配線する。</summary>
        public void Show(string target)
        {
            foreach (var kv in _screens)
                kv.Value.SetActive(kv.Key == target);
            _current = target;

            // #208: 背景の全国裏試合の消化ペースを画面ごとに切り替える。ライブ観戦中は停止（2D再生の
            // 滑らかさを守る）、静止画面（スタメン設定・結果）は全開で集中消化、それ以外は通常レート。
            NationBackgroundSim.SetThrottle(ThrottleFor(target));

            if (!_screens.TryGetValue(target, out var go)) return;
            var doc = go.GetComponent<UIDocument>();
            var root = doc != null ? doc.rootVisualElement : null;
            if (root == null) return;

            // SetActive(true) で UIDocument がツリーを再構築するたびにナビを配線し直し、
            // 共通トップバー（Components/TopBar.uxml）のアクティブタブ強調も付け直す。
            // 選手分析は「選手」タブの下の画面＝トップバーでは「選手」を選択状態にする（issue #1969）。
            var activeTab = target == "PlayerAnalytics" ? "PlayerList" : target;
            foreach (var (navName, goName) in Map)
            {
                var item = root.Q<VisualElement>(navName);
                if (item == null) continue;
                item.EnableInClassList("nav__item--on", goName == activeTab);   // 現在画面のタブを強調
                var next = goName; // クロージャ捕捉
                // 即 Show せず遅延（再入防止）。Update が次フレームで実際の切替を行う。
                // セーブ画面は入口が3つ（タイトル／ホームのメニュー／このタブ）で見た目と操作が変わるため、
                // タブから開くときだけここで Tab を立てる（他2つは各呼び出し元が遷移直前に設定する）。
                item.RegisterCallback<ClickEvent>(_ =>
                {
                    if (next == "SaveSlots") SaveSlots.Entry = SaveSlotsEntry.Tab;
                    _pending = next;
                });
            }

            // プレイヤーが待つしかない場面（セーブ/ロード・裏試合の結果待ち・試合開始/結果集計の重い
            // 後処理）を画面によらず必ず見せる。出す/消すはポップアップ側が毎コマ判定する。
            LoadingPopup.Attach(root);
        }
    }
}
