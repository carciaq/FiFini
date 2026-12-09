using System.Text;
using Fifini.Core.Focus;
using Fifini.Core.Settings;
using Fifini.Runtime.Replay;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fifini.Runtime.Focus
{
    /// <summary>
    /// C3 · info card of the active focus mode (PLAN step 49): technique name, key equations, live parameter values
    /// (read from <see cref="SimSettings"/> and the simulators a few times per second) and the presentation section.
    /// Built in C# under the root of the scene's existing <see cref="UIDocument"/> (B6's layout is not edited), with
    /// inline styles. Hidden in Full view; the header button collapses it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FocusInfoCard : MonoBehaviour
    {
        [Tooltip("The UI document to add the card to (B6's \"Fifini UI\"). Found automatically if empty.")]
        [SerializeField] UIDocument document;
        [SerializeField] float refreshInterval = 0.2f;
        [SerializeField] bool startCollapsed;

        static readonly Color Background = new Color(0.04f, 0.06f, 0.09f, 0.86f);
        static readonly Color Accent = new Color(0.30f, 0.85f, 0.55f);
        static readonly Color Muted = new Color(0.70f, 0.75f, 0.80f);
        static readonly Color Equation = new Color(0.85f, 0.92f, 1f);

        public UIDocument Document { get => document; set => document = value; }
        public bool Collapsed { get; private set; }

        VisualElement _boundRoot, _card, _body;
        Label _title, _technique, _equations, _live, _section;
        Button _toggle;
        FocusTarget _shown = (FocusTarget)(-1);
        float _nextRefresh;
        float _nextDocumentSearch;
        readonly StringBuilder _sb = new StringBuilder(512);

        void Awake() => Collapsed = startCollapsed;

        void OnDisable()
        {
            _card?.RemoveFromHierarchy();
            _boundRoot = null;
            _card = null;
            _shown = (FocusTarget)(-1);
        }

        void Update()
        {
            // The scene step binds B6's document; without one, look for any UIDocument once per second.
            if (document == null && Time.unscaledTime >= _nextDocumentSearch)
            {
                _nextDocumentSearch = Time.unscaledTime + 1f;
                document = FindFirstObjectByType<UIDocument>();
            }
            var root = document != null ? document.rootVisualElement : null;
            if (root == null) return;
            // UIDocument rebuilds its tree when re-enabled or live-reloaded: attach to the new one.
            if (root != _boundRoot || _card == null || _card.parent != root) Build(root);

            var host = SimulationHost.Instance;
            var s = host != null ? host.Settings : null;
            var focus = s != null ? s.Focus : FocusTarget.Full;
            var text = FocusCards.Get(focus);

            _card.style.display = text == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (text == null) { _shown = focus; return; }

            if (focus != _shown)
            {
                _shown = focus;
                _title.text = text.Title.ToUpperInvariant();
                _technique.text = text.Technique;
                _equations.text = string.Join("\n", text.Equations);
                _section.text = text.Section;
                _nextRefresh = 0f;
            }

            if (!Collapsed && Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + refreshInterval;
                _live.text = FocusLiveValues.Describe(focus, s, FocusDirector.Instance, ReplayController.Instance, _sb);
            }
        }

        // ---------- layout ----------

        void Build(VisualElement root)
        {
            _card?.RemoveFromHierarchy();
            _boundRoot = root;

            _card = new VisualElement { name = "focus-card", pickingMode = PickingMode.Position };
            var st = _card.style;
            st.position = Position.Absolute;
            st.left = 18;
            st.top = 190;
            st.width = 420;
            st.backgroundColor = Background;
            st.borderLeftWidth = 3;
            st.borderLeftColor = Accent;
            st.borderTopRightRadius = 4;
            st.borderBottomRightRadius = 4;
            Pad(st, 10, 14);

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.alignItems = Align.Center;

            var titles = new VisualElement();
            var kicker = MakeLabel("FOCUS", 10, Accent, true);
            _title = MakeLabel("", 16, Color.white, true);
            titles.Add(kicker);
            titles.Add(_title);
            header.Add(titles);

            _toggle = new Button(ToggleCollapsed) { name = "focus-card-toggle" };
            _toggle.style.width = 26;
            _toggle.style.height = 22;
            header.Add(_toggle);
            _card.Add(header);

            _body = new VisualElement { name = "focus-card-body" };
            _technique = MakeLabel("", 12, Muted, false);
            _technique.style.marginTop = 2;
            _body.Add(_technique);

            _body.Add(SectionHeading("EQUATIONS"));
            _equations = MakeLabel("", 12, Equation, false);
            _body.Add(_equations);

            _body.Add(SectionHeading("LIVE"));
            _live = MakeLabel("", 12, Color.white, false);
            _body.Add(_live);

            _section = MakeLabel("", 11, Accent, false);
            _section.style.marginTop = 8;
            _body.Add(_section);
            _card.Add(_body);

            root.Add(_card);
            _shown = (FocusTarget)(-1);
            ApplyCollapsed();
        }

        void ToggleCollapsed()
        {
            Collapsed = !Collapsed;
            ApplyCollapsed();
            _nextRefresh = 0f;
        }

        void ApplyCollapsed()
        {
            if (_body != null) _body.style.display = Collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            if (_toggle != null) _toggle.text = Collapsed ? "+" : "–";
        }

        static Label SectionHeading(string text)
        {
            var l = MakeLabel(text, 10, Accent, true);
            l.style.marginTop = 8;
            l.style.marginBottom = 2;
            return l;
        }

        static Label MakeLabel(string text, int size, Color color, bool bold)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.whiteSpace = WhiteSpace.Normal;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.marginLeft = 0;
            l.style.paddingLeft = 0;
            return l;
        }

        static void Pad(IStyle st, float vertical, float horizontal)
        {
            st.paddingTop = vertical;
            st.paddingBottom = vertical;
            st.paddingLeft = horizontal;
            st.paddingRight = horizontal;
        }
    }
}
