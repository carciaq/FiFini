using System;
using System.Collections.Generic;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fifini.Runtime.Game
{
    /// <summary>
    /// G3a: the game's UI Toolkit screens, built in code on this object's <see cref="UIDocument"/> and styled by
    /// <c>Assets/_Project/UI/Game/FifiniGame.uss</c> (<see cref="StyleSheet"/>):
    /// main menu (Menu), level intro card (LevelIntro), HUD (Aim … Result, also under the level-end cards),
    /// result banner (Result), level complete / level failed cards, game over, pause overlay (<see cref="IGameDirector.Paused"/>).
    /// <para>Reads the director from <see cref="GameDirectorLocator"/> (also when it appears later) and its
    /// <see cref="IGameSession"/>; the extra fields (attempt, shots taken, target reached / lost, run completed) come from
    /// <see cref="GameDirector.Rules"/> when the director is a <see cref="GameDirector"/>, otherwise they are derived from
    /// <see cref="IGameSession"/>. Buttons call <see cref="IGameDirector.StartRun"/>, <see cref="IGameDirector.ReturnToMenu"/>,
    /// <see cref="IGameDirector.Paused"/> and <see cref="GameDirector.Confirm"/> / <see cref="GameDirector.Quit"/>.</para>
    /// <para>Buttons only exist outside the Aim phase or while paused, and the director takes no swipe then, so a
    /// click on the UI can never start a shot. Buttons are not focusable, so Space / Enter only reach the director.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class GameHudController : MonoBehaviour
    {
        [Tooltip("Assets/_Project/UI/Game/FifiniGame.uss (set by the scene step).")]
        [SerializeField] StyleSheet styleSheet;

        public StyleSheet StyleSheet { get => styleSheet; set => styleSheet = value; }

        /// <summary>One screen: shown with a fade (USS class <c>fh-shown</c>), removed from layout when hidden.</summary>
        sealed class Layer
        {
            public VisualElement Root;
            public bool Wanted;

            public void Set(bool show)
            {
                if (Root == null || show == Wanted) return;
                Wanted = show;
                if (show)
                {
                    Root.style.display = DisplayStyle.Flex;
                    // One tick later, so the element is laid out with opacity 0 before the class starts the transition.
                    Root.schedule.Execute(() => { if (Wanted) Root.AddToClassList("fh-shown"); });
                }
                else
                {
                    Root.RemoveFromClassList("fh-shown");
                    Root.schedule.Execute(() => { if (!Wanted) Root.style.display = DisplayStyle.None; }).StartingIn(280);
                }
            }
        }

        UIDocument _doc;
        VisualElement _root;
        IGameDirector _director;
        IGameSession _session;
        bool _warnedNoStyle;

        readonly List<HudShotMark> _marks = new List<HudShotMark>();

        // Layers
        Layer _hud, _banner, _intro, _levelEnd, _gameOver, _menu, _pause;

        // HUD
        Label _score, _levelLine, _shotLine, _target, _status, _targetText, _windSpeed, _windWords;
        readonly List<HudHeart> _hudHearts = new List<HudHeart>();
        VisualElement _ticks;
        readonly List<VisualElement> _tickElements = new List<VisualElement>();
        HudArrow _windArrow;
        VisualElement _windPanel;
        Label _viewHint;

        // Banner
        VisualElement _bannerBox;
        Label _bannerWord, _bannerSub;

        // Intro
        Label _introHeader, _introTitle, _introTarget, _introShots, _introWall, _introWind, _introAttempt;
        HudArrow _introArrow;
        VisualElement _introProgressFill;

        // Level end
        Label _endTitle, _endSub, _endLife, _endInfo;
        VisualElement _endHeartsRow;
        readonly List<HudHeart> _endHearts = new List<HudHeart>();

        // Game over
        Label _overTitle, _overGoals, _overInfo;

        // ======================================================================================================
        // Lifecycle

        void OnEnable()
        {
            _doc = GetComponent<UIDocument>();
            EnsureBuilt();
            GameDirectorLocator.Changed += Bind;
            Bind(GameDirectorLocator.Current);
        }

        void OnDisable()
        {
            GameDirectorLocator.Changed -= Bind;
            Bind(null);
        }

        void Update()
        {
            if (!EnsureBuilt()) return;
            if (_director != null && !ReferenceEquals(_director.Session, _session)) Bind(_director);
            Refresh();
        }

        /// <summary>Builds the screens on the document's root (again if the document recreated its tree).</summary>
        bool EnsureBuilt()
        {
            if (_doc == null) _doc = GetComponent<UIDocument>();
            var docRoot = _doc != null ? _doc.rootVisualElement : null;
            if (docRoot == null) return false;
            if (_root != null && _root.parent == docRoot) return true;

            if (styleSheet != null)
            {
                if (!docRoot.styleSheets.Contains(styleSheet)) docRoot.styleSheets.Add(styleSheet);
            }
            else if (!_warnedNoStyle)
            {
                _warnedNoStyle = true;
                Debug.LogWarning("[FiFini] GameHudController: no style sheet assigned (FifiniGame.uss); the game UI will be unstyled. " +
                                 "Run FiFini > Build Scene.", this);
            }

            _root?.RemoveFromHierarchy();
            Build(docRoot);
            return true;
        }

        void Bind(IGameDirector director)
        {
            if (_session != null)
            {
                _session.PhaseChanged -= OnPhaseChanged;
                _session.ShotResolved -= OnShotResolved;
                _session.LevelFailed -= OnLevelFailed;
            }
            _director = director;
            _session = director != null ? director.Session : null;
            if (_session != null)
            {
                _session.PhaseChanged += OnPhaseChanged;
                _session.ShotResolved += OnShotResolved;
                _session.LevelFailed += OnLevelFailed;
            }
            ClearMarks();
        }

        // ======================================================================================================
        // Session view (concrete GameSession when available, IGameSession otherwise)

        GameSession Rules => _director is GameDirector gd ? gd.Rules : _session as GameSession;

        int LevelNumber => Rules != null ? Rules.LevelNumber : _session.LevelIndex + 1;

        int ShotsTaken
        {
            get
            {
                if (Rules != null) return Rules.ShotsTaken;
                var level = _session.CurrentLevel;
                return level != null ? Mathf.Max(0, level.ShotsAllowed - _session.ShotsLeft) : 0;
            }
        }

        int GoalsNeeded => _session.CurrentLevel?.Target != null ? _session.CurrentLevel.Target.GoalsNeeded : 1;

        bool TargetReached => Rules != null ? Rules.IsTargetReached : _session.TargetGoals >= GoalsNeeded;

        bool TargetLost => Rules != null
            ? Rules.IsTargetLost
            : !TargetReached && GoalsNeeded - _session.TargetGoals > _session.ShotsLeft;

        // ======================================================================================================
        // Events

        void OnPhaseChanged(GamePhase from, GamePhase to)
        {
            if (to == GamePhase.LevelIntro || to == GamePhase.Menu) ClearMarks();
        }

        void OnShotResolved(ShotResult result)
        {
            if (_session == null) return;
            var level = _session.CurrentLevel;
            int index = ShotsTaken - 1;
            if (level == null || index < 0) return;
            while (_marks.Count <= index) _marks.Add(HudShotMark.Pending);
            _marks[index] = GameHudText.MarkFor(level, result);
            _marksVersion++;
            ShowBanner(level, result);
        }

        void OnLevelFailed(int level, int livesLeft)
        {
            // Big hearts on the card: show the life that is about to go, then take it with the transition.
            for (int i = 0; i < _endHearts.Count; i++)
            {
                _endHearts[i].Lost = i > livesLeft;
                _endHearts[i].style.display = DisplayStyle.Flex;
            }
            int lostIndex = livesLeft;
            if (lostIndex >= 0 && lostIndex < _endHearts.Count)
            {
                var heart = _endHearts[lostIndex];
                heart.Lost = false;
                heart.schedule.Execute(() => heart.Lost = true).StartingIn(450);
            }
        }

        // ======================================================================================================
        // Buttons

        void OnPlay()
        {
            if (_director == null) return;
            if (_director.Paused) _director.Paused = false;
            ClearMarks();   // StartRun from LevelIntro raises no PhaseChanged
            _director.StartRun();
        }

        void OnMenu()
        {
            if (_director == null) return;
            if (_director.Paused) _director.Paused = false;
            _director.ReturnToMenu();
        }

        void OnResume()
        {
            if (_director != null && _director.Paused) _director.Paused = false;
        }

        void OnQuit()
        {
            if (_director is GameDirector gd) gd.Quit();
            else Application.Quit();
        }

        /// <summary>Click on a card: what Space does (skip the intro, continue after a level).</summary>
        void OnConfirm()
        {
            if (_director == null || _session == null || _director.Paused) return;
            if (_director is GameDirector gd) { gd.Confirm(); return; }
            switch (_session.Phase)
            {
                case GamePhase.Menu: _director.StartRun(); break;
                case GamePhase.LevelIntro: _session.BeginShots(); break;
                case GamePhase.LevelComplete:
                case GamePhase.LevelFailed:
                case GamePhase.GameOver: _session.Continue(); break;
            }
        }

        // ======================================================================================================
        // Refresh (every frame; setters only touch the tree when a value changes)

        void Refresh()
        {
            if (_director == null || _session == null)
            {
                SetLayers(false, false, false, false, false, false, false);
                return;
            }

            GamePhase phase = _session.Phase;
            bool paused = _director.Paused;
            bool shotPhase = phase == GamePhase.Aim || phase == GamePhase.RunUp || phase == GamePhase.Flight || phase == GamePhase.Result;
            bool levelEnd = phase == GamePhase.LevelComplete || phase == GamePhase.LevelFailed;

            SetLayers(hud: shotPhase || levelEnd,
                      banner: phase == GamePhase.Result,
                      intro: phase == GamePhase.LevelIntro,
                      levelEndCard: levelEnd,
                      gameOver: phase == GamePhase.GameOver,
                      menu: phase == GamePhase.Menu,
                      pause: paused);

            var level = _session.CurrentLevel;
            if (level == null) return;

            if (_intro.Wanted) RefreshIntroProgress();

            // Texts are rebuilt only when something they show changed (no string garbage every frame).
            int key = StateKey(phase, level);
            if (key == _lastKey && !_dirty) return;
            _lastKey = key;
            _dirty = false;

            if (_hud.Wanted) RefreshHud(level, phase);
            if (_intro.Wanted) RefreshIntro(level);
            if (_levelEnd.Wanted) RefreshLevelEnd(level, phase);
            if (_gameOver.Wanted) RefreshGameOver();
        }

        int _lastKey;
        bool _dirty = true;

        int StateKey(GamePhase phase, LevelDefinition level)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)phase;
                h = h * 31 + _session.Goals;
                h = h * 31 + _session.Lives;
                h = h * 31 + _session.LevelIndex;
                h = h * 31 + _session.TargetGoals;
                h = h * 31 + ShotsTaken;
                h = h * 31 + (Rules != null ? Rules.Attempt : 0);
                h = h * 31 + (Rules != null && Rules.RunCompleted ? 1 : 0);
                h = h * 31 + (level.GetHashCode());
                h = h * 31 + _marksVersion;
                h = h * 31 + (_hud.Wanted ? 1 : 0) + (_intro.Wanted ? 2 : 0) + (_levelEnd.Wanted ? 4 : 0) + (_gameOver.Wanted ? 8 : 0);
                return h;
            }
        }

        void SetLayers(bool hud, bool banner, bool intro, bool levelEndCard, bool gameOver, bool menu, bool pause)
        {
            _hud.Set(hud);
            _banner.Set(banner);
            _intro.Set(intro);
            _levelEnd.Set(levelEndCard);
            _gameOver.Set(gameOver);
            _menu.Set(menu);
            _pause.Set(pause);
        }

        void RefreshHud(LevelDefinition level, GamePhase phase)
        {
            SetText(_score, _session.Goals.ToString());
            for (int i = 0; i < _hudHearts.Count; i++) _hudHearts[i].Lost = i >= _session.Lives;

            int levels = _session.Levels != null ? _session.Levels.Count : 0;
            SetText(_levelLine, $"{GameHudText.LevelHeader(LevelNumber, levels).ToUpperInvariant()}  -  {level.Title}");
            int taken = ShotsTaken;
            SetText(_shotLine, GameHudText.ShotCounter(GameHudText.DisplayShotNumber(phase, taken, level.ShotsAllowed), level.ShotsAllowed));

            // Ticks: one per shot of the attempt.
            int count = Mathf.Max(1, level.ShotsAllowed);
            while (_tickElements.Count < count)
            {
                var t = new VisualElement { pickingMode = PickingMode.Ignore };
                t.AddToClassList("fh-tick");
                _ticks.Add(t);
                _tickElements.Add(t);
            }
            bool aiming = phase == GamePhase.Aim || phase == GamePhase.RunUp || phase == GamePhase.Flight;
            for (int i = 0; i < _tickElements.Count; i++)
            {
                var t = _tickElements[i];
                bool used = i < count;
                SetDisplay(t, used);
                if (!used) continue;
                HudShotMark mark = i < _marks.Count ? _marks[i] : HudShotMark.Pending;
                t.EnableInClassList("fh-tick--goal", mark == HudShotMark.Goal);
                t.EnableInClassList("fh-tick--zone-miss", mark == HudShotMark.GoalOutsideZone);
                t.EnableInClassList("fh-tick--miss", mark == HudShotMark.Miss);
                t.EnableInClassList("fh-tick--played", mark == HudShotMark.Pending && i < taken);   // played before the UI bound
                t.EnableInClassList("fh-tick--current", aiming && i == taken);
            }

            SetText(_target, GameHudText.TargetProgress(_session.TargetGoals, GoalsNeeded));
            bool reached = TargetReached, lost = !reached && TargetLost;
            SetText(_status, reached ? "TARGET REACHED" : lost ? "TARGET LOST" : "");
            _status.EnableInClassList("fh-status--reached", reached);
            _status.EnableInClassList("fh-status--lost", lost);
            SetDisplay(_status, reached || lost);
            SetText(_targetText, GameHudText.TargetText(level));
            SetDisplay(_viewHint, phase == GamePhase.Aim && level.Type == SetPieceType.FreeKick);

            bool windy = level.WindSpeed >= GameHudText.CalmWindSpeed;
            float angle = GameHudText.WindScreenAngleDegrees(level);
            SetDisplay(_windArrow, windy);
            _windArrow.AngleDegrees = angle;
            SetText(_windSpeed, GameHudText.WindSpeedText(level.WindSpeed));
            SetText(_windWords, windy ? GameHudText.WindWords(angle) : "");
            SetDisplay(_windWords, windy);
        }

        void RefreshIntro(LevelDefinition level)
        {
            int levels = _session.Levels != null ? _session.Levels.Count : 0;
            SetText(_introHeader, GameHudText.LevelHeader(LevelNumber, levels).ToUpperInvariant());
            SetText(_introTitle, level.Title);
            SetText(_introTarget, GameHudText.TargetText(level));
            SetText(_introShots, GameHudText.Count(level.ShotsAllowed, "shot"));
            SetText(_introWall, level.Type == SetPieceType.FreeKick || level.WallPlayers > 0
                ? GameHudText.WallText(level.WallPlayers)
                : GameHudText.SetPieceName(level.Type).Substring(0, 1).ToUpperInvariant() + GameHudText.SetPieceName(level.Type).Substring(1));
            bool windy = level.WindSpeed >= GameHudText.CalmWindSpeed;
            float angle = GameHudText.WindScreenAngleDegrees(level);
            _introArrow.AngleDegrees = angle;
            SetDisplay(_introArrow, windy);
            SetText(_introWind, windy ? $"{GameHudText.WindSpeedText(level.WindSpeed)}, {GameHudText.WindWords(angle)}" : "No wind");

            int attempt = Rules != null ? Rules.Attempt : 1;
            SetText(_introAttempt, attempt > 1 ? $"Attempt {attempt}" : "");
            SetDisplay(_introAttempt, attempt > 1);
        }

        /// <summary>Intro timer bar (every frame; no allocations).</summary>
        void RefreshIntroProgress()
        {
            float progress = 0f;
            if (_director is GameDirector gd && gd.IntroSeconds > 0f) progress = Mathf.Clamp01(gd.PhaseTime / gd.IntroSeconds);
            if (!Mathf.Approximately(progress, _introProgress))
            {
                _introProgress = progress;
                _introProgressFill.style.width = Length.Percent(progress * 100f);
            }
        }

        float _introProgress = -1f;

        int _marksVersion;

        void ClearMarks()
        {
            _marks.Clear();
            _marksVersion++;
        }

        void RefreshLevelEnd(LevelDefinition level, GamePhase phase)
        {
            bool complete = phase == GamePhase.LevelComplete;
            int levelGoals = Rules != null ? Rules.LevelGoals : _session.TargetGoals;
            int levels = _session.Levels != null ? _session.Levels.Count : 0;

            SetText(_endTitle, complete ? "LEVEL COMPLETE" : "TARGET MISSED");
            _endTitle.EnableInClassList("fh-accent-text", complete);
            SetText(_endSub, $"{GameHudText.Count(levelGoals, "goal")} this level  -  {GameHudText.TargetProgress(_session.TargetGoals, GoalsNeeded)}");
            SetDisplay(_endLife, !complete);
            SetText(_endLife, "-1 LIFE");
            SetDisplay(_endHeartsRow, !complete);

            string info;
            if (complete)
                info = _session.LevelIndex + 1 < levels ? $"Next: {_session.Levels[_session.LevelIndex + 1].Title}" : "That was the last level!";
            else
                info = _session.Lives > 0 ? $"{GameHudText.Count(_session.Lives, "life", "lives")} left - try again" : "No lives left";
            SetText(_endInfo, info);
        }

        void RefreshGameOver()
        {
            bool completed = Rules != null && Rules.RunCompleted;
            int levels = _session.Levels != null ? _session.Levels.Count : 0;
            SetText(_overTitle, completed ? "RUN COMPLETED!" : "GAME OVER");
            _overTitle.EnableInClassList("fh-accent-text", completed);
            SetText(_overGoals, _session.Goals.ToString());
            SetText(_overInfo, completed ? $"All {levels} levels cleared" : $"Reached level {LevelNumber} / {levels}");
        }

        void ShowBanner(LevelDefinition level, ShotResult result)
        {
            if (_bannerBox == null) return;
            HudShotMark mark = GameHudText.MarkFor(level, result);
            SetText(_bannerWord, GameHudText.OutcomeBanner(result.Outcome));
            _bannerBox.EnableInClassList("fh-banner--goal", result.IsGoal);
            _bannerBox.EnableInClassList("fh-banner--post", result.Outcome == ShotOutcome.Post);
            _bannerBox.EnableInClassList("fh-banner--zone", mark == HudShotMark.GoalOutsideZone);
            string sub = mark == HudShotMark.Goal ? "+1" : mark == HudShotMark.GoalOutsideZone ? "+1  -  outside the zone" : "";
            SetText(_bannerSub, sub);
            SetDisplay(_bannerSub, sub.Length > 0);
        }

        // ======================================================================================================
        // Tree

        void Build(VisualElement docRoot)
        {
            _root = Make<VisualElement>("fh-root");
            _root.name = "fifini-game-ui";
            _dirty = true;
            _introProgress = -1f;
            docRoot.Add(_root);
            _tickElements.Clear();
            _hudHearts.Clear();
            _endHearts.Clear();

            BuildHud();
            BuildBanner();
            BuildIntro();
            BuildLevelEnd();
            BuildGameOver();
            BuildMenu();
            BuildPause();
        }

        Layer NewLayer(params string[] classes)
        {
            var el = Make<VisualElement>("fh-layer");
            foreach (var c in classes) el.AddToClassList(c);
            el.style.display = DisplayStyle.None;
            _root.Add(el);
            return new Layer { Root = el };
        }

        void BuildHud()
        {
            _hud = NewLayer();
            _hud.Root.pickingMode = PickingMode.Ignore;

            var left = Make<VisualElement>("fh-panel", "fh-hud-left");
            left.Add(Text("GOALS", "fh-label-small"));
            _score = Text("0", "fh-score");
            left.Add(_score);
            var hearts = Make<VisualElement>("fh-hearts");
            for (int i = 0; i < GameRules.StartingLives; i++)
            {
                var h = new HudHeart();
                _hudHearts.Add(h);
                hearts.Add(h);
            }
            left.Add(hearts);
            _hud.Root.Add(left);

            var centre = Make<VisualElement>("fh-hud-level");
            var panel = Make<VisualElement>("fh-panel", "fh-hud-level-panel");
            _levelLine = Text("", "fh-level-line");
            _shotLine = Text("", "fh-shot-line");
            _ticks = Make<VisualElement>("fh-ticks");
            var targetRow = Make<VisualElement>("fh-target-row");
            _target = Text("", "fh-target");
            _status = Text("", "fh-status");
            targetRow.Add(_target);
            targetRow.Add(_status);
            _targetText = Text("", "fh-target-text");
            panel.Add(_levelLine);
            panel.Add(_shotLine);
            panel.Add(_ticks);
            panel.Add(targetRow);
            panel.Add(_targetText);
            centre.Add(panel);
            _hud.Root.Add(centre);

            _windPanel = Make<VisualElement>("fh-panel", "fh-hud-right");
            _windPanel.Add(Text("WIND", "fh-label-small"));
            var windRow = Make<VisualElement>("fh-wind-row");
            _windArrow = new HudArrow();
            _windSpeed = Text("", "fh-wind-speed");
            windRow.Add(_windArrow);
            windRow.Add(_windSpeed);
            _windPanel.Add(windRow);
            _windWords = Text("", "fh-wind-words");
            _windPanel.Add(_windWords);
            _hud.Root.Add(_windPanel);

            _hud.Root.Add(Text("Esc  Pause", "fh-esc"));
            _viewHint = Text("A / D or drag beside the ball  -  move the view", "fh-esc", "fh-view-hint");
            _hud.Root.Add(_viewHint);
        }

        void BuildBanner()
        {
            _banner = NewLayer();
            _banner.Root.pickingMode = PickingMode.Ignore;
            var wrap = Make<VisualElement>("fh-banner-wrap");
            _bannerBox = Make<VisualElement>("fh-banner");
            _bannerWord = Text("", "fh-banner__word");
            _bannerSub = Text("", "fh-banner__sub");
            _bannerBox.Add(_bannerWord);
            _bannerBox.Add(_bannerSub);
            wrap.Add(_bannerBox);
            _banner.Root.Add(wrap);
        }

        void BuildIntro()
        {
            _intro = NewLayer("fh-dim");
            _intro.Root.pickingMode = PickingMode.Position;
            _intro.Root.RegisterCallback<ClickEvent>(_ => OnConfirm());
            var card = Make<VisualElement>("fh-card");
            _introHeader = Text("", "fh-kicker");
            _introTitle = Text("", "fh-title");
            _introTarget = Text("", "fh-subtitle", "fh-accent-text");
            card.Add(_introHeader);
            card.Add(_introTitle);
            card.Add(_introTarget);

            var chips = Make<VisualElement>("fh-chips");
            _introShots = Chip(chips, null);
            _introWall = Chip(chips, null);
            _introArrow = new HudArrow();
            _introWind = Chip(chips, _introArrow);
            card.Add(chips);

            _introAttempt = Text("", "fh-hint", "fh-accent-text");
            card.Add(_introAttempt);

            var progress = Make<VisualElement>("fh-progress");
            _introProgressFill = Make<VisualElement>("fh-progress-fill");
            progress.Add(_introProgressFill);
            card.Add(progress);
            card.Add(Text("Click or press Space to start", "fh-hint"));
            _intro.Root.Add(card);
        }

        void BuildLevelEnd()
        {
            _levelEnd = NewLayer("fh-dim");
            _levelEnd.Root.pickingMode = PickingMode.Position;
            _levelEnd.Root.RegisterCallback<ClickEvent>(_ => OnConfirm());
            var card = Make<VisualElement>("fh-card");
            _endTitle = Text("", "fh-title");
            _endSub = Text("", "fh-subtitle", "fh-dim-text");
            _endLife = Text("", "fh-life");
            _endHeartsRow = Make<VisualElement>("fh-hearts-big");
            for (int i = 0; i < GameRules.StartingLives; i++)
            {
                var h = new HudHeart();
                _endHearts.Add(h);
                _endHeartsRow.Add(h);
            }
            _endInfo = Text("", "fh-subtitle");
            _endInfo.style.marginTop = 18;
            card.Add(_endTitle);
            card.Add(_endSub);
            card.Add(_endLife);
            card.Add(_endHeartsRow);
            card.Add(_endInfo);
            card.Add(Text("Click or press Space to continue", "fh-hint"));
            _levelEnd.Root.Add(card);
        }

        void BuildGameOver()
        {
            _gameOver = NewLayer("fh-dim-strong");
            var card = Make<VisualElement>("fh-card");
            _overTitle = Text("", "fh-title");
            card.Add(_overTitle);
            card.Add(Text("TOTAL GOALS", "fh-kicker"));
            _overGoals = Text("0", "fh-big-number");
            card.Add(_overGoals);
            _overInfo = Text("", "fh-subtitle", "fh-dim-text");
            card.Add(_overInfo);
            var row = Make<VisualElement>("fh-buttons-row");
            row.Add(MakeButton("Play again", OnPlay, primary: true));
            row.Add(MakeButton("Menu", OnMenu));
            card.Add(row);
            _gameOver.Root.Add(card);
        }

        void BuildMenu()
        {
            _menu = NewLayer("fh-dim-strong", "fh-menu");
            _menu.Root.Add(Text("FiFini", "fh-logo"));
            _menu.Root.Add(Make<VisualElement>("fh-logo-bar"));
            _menu.Root.Add(Text("SET-PIECE SHOOTING", "fh-tagline"));
            var buttons = Make<VisualElement>("fh-buttons");
            buttons.Add(MakeButton("Play", OnPlay, primary: true));
            buttons.Add(MakeButton("Quit", OnQuit));
            _menu.Root.Add(buttons);
            _menu.Root.Add(Text("Drag from the ball to shoot. Bend the swipe to curl it.", "fh-hint"));
        }

        void BuildPause()
        {
            _pause = NewLayer("fh-dim-strong");
            var card = Make<VisualElement>("fh-card");
            card.Add(Text("PAUSED", "fh-title"));
            var buttons = Make<VisualElement>("fh-buttons");
            buttons.Add(MakeButton("Resume", OnResume, primary: true));
            buttons.Add(MakeButton("Restart run", OnPlay));
            buttons.Add(MakeButton("Menu", OnMenu));
            buttons.Add(MakeButton("Quit", OnQuit));
            card.Add(buttons);
            card.Add(Text("Esc to resume", "fh-hint"));
            _pause.Root.Add(card);
        }

        // ======================================================================================================
        // Helpers

        static T Make<T>(params string[] classes) where T : VisualElement, new()
        {
            var el = new T();
            foreach (var c in classes) el.AddToClassList(c);
            if (!(el is Button)) el.pickingMode = PickingMode.Ignore;
            return el;
        }

        static Label Text(string text, params string[] classes)
        {
            var label = Make<Label>(classes);
            label.text = text;
            return label;
        }

        static Label Chip(VisualElement parent, VisualElement icon)
        {
            var chip = Make<VisualElement>("fh-chip");
            if (icon != null) chip.Add(icon);
            var label = Text("", "fh-chip-label");
            chip.Add(label);
            parent.Add(chip);
            return label;
        }

        static Button MakeButton(string text, Action onClick, bool primary = false)
        {
            var button = new Button(() => { Feel.GameAudio.Instance?.PlayUiClick(); onClick?.Invoke(); }) { text = text, focusable = false };
            button.AddToClassList("fh-button");
            if (primary) button.AddToClassList("fh-button--primary");
            return button;
        }

        static void SetText(Label label, string text)
        {
            if (label != null && label.text != text) label.text = text;
        }

        static void SetDisplay(VisualElement el, bool visible)
        {
            if (el == null) return;
            var d = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (el.style.display.value != d || el.style.display.keyword != StyleKeyword.Undefined) el.style.display = d;
        }
    }
}
