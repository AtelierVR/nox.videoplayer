using System;
using System.Collections.Generic;
using System.Linq;
using Nox.CCK.Language;
using Nox.UI;
using Nox.UI.Declarative;
using Nox.UI.Declarative.Layouts;
using Nox.VideoPlayer.Runtime.Helpers;
using UnityEngine;
using UnityEngine.Events;

namespace Nox.VideoPlayer.Runtime.Clients {
	/// <summary>
	/// Declarative video player page: the video of the selected player with its overlays (title,
	/// play/pause, loading indicator and the bottom bar), rebuilt from the same rules as the legacy
	/// <c>video_player.prefab</c>: a seek bar for a media, an elapsed clock for a live stream, and
	/// nothing when the player holds no media (<see cref="PlayType.None"/>).
	/// </summary>
	public sealed class VideoPlayerDocument : UiDocument {
		public static string GetStaticKey()
			=> "video_player";

		internal static IDocument Create(IContext context)
		  => context?.Path == GetStaticKey()
		  ? new VideoPlayerDocument(context).Build()
		  : null;

		public override string Path
			=> GetStaticKey();

		/// <summary>Idle time, in seconds, during which the pointer must stay still to seek.</summary>
		private const float SeekHold = 0.6f;

		private IContext _context;
		private Dictionary<string, object> _arguments = new();
		private int _selected;
		private IVideoPlayer _player;
		private Material _material;
		private Sprite _spinner;
		private bool _managerBound;
		private bool _playerBound;
		private bool _seeking;
		private float _seekValue;
		private float _seekUntil;

		private readonly UnityAction<IVideoPlayer> _registered;

		public VideoPlayerDocument(IContext context) : base(context)
			=> _registered = OnPlayersChanged;

		public override UiNode Render(IContext context) {
			_context = context;
			ApplyArguments(context);
			BindManager();
			Sync();
			SyncResolve();

			return Ui.Styled(VideoPlayerStyles.Sheet, UiLayout.Card(1f, Surface()));
		}

		#region Lifecycle

		public override void Dispose() {
			UnbindPlayer();

			if (_managerBound) {
				VideoPlayerManager.OnRegistered.RemoveListener(_registered);
				VideoPlayerManager.OnUnRegistered.RemoveListener(_registered);
				_managerBound = false;
			}

			if (_material) {
				UnityEngine.Object.Destroy(_material);
				_material = null;
			}

			_context = null;
			_arguments = null;
			_player = null;
			_spinner = null;
		}

		private void ApplyArguments(IContext context) {
			var arguments = context.Arguments;

			if (ReferenceEquals(_arguments, arguments))
				return;

			_arguments = arguments;

			var selected = context.Get<int>("video", -1);

			if (selected >= 0 && selected != _selected) {
				_selected = selected;
				UnbindPlayer();
				_player = null;
			}
		}

		private void BindManager() {
			if (_managerBound)
				return;

			_managerBound = true;
			VideoPlayerManager.OnRegistered.AddListener(_registered);
			VideoPlayerManager.OnUnRegistered.AddListener(_registered);
		}

		private void Sync() {
			var player = Resolve();

			if (ReferenceEquals(player, _player))
				return;

			UnbindPlayer();
			_player = player;
			_resolve = null;
			_pickedQuality = -1f;
			BindPlayer();
		}

		/// <summary>
		/// The picked quality only applies to the media it was picked for: another media plays its best one.
		/// </summary>
		private void SyncResolve() {
			var resolve = (_player as IVideoPlayerSource)?.Resolve;

			if (ReferenceEquals(resolve, _resolve))
				return;

			_resolve = resolve;
			_pickedQuality = -1f;
		}

		private IVideoPlayer Resolve() {
			if (VideoPlayerManager.VideoPlayers.Count <= 0) {
				_selected = 0;
				return null;
			}

			var player = VideoPlayerManager.VideoPlayers.FirstOrDefault(value => value.GetId() == _selected);

			if (player != null)
				return player;

			player = VideoPlayerManager.ActiveVideoPlayers.FirstOrDefault();
			_selected = player?.GetId() ?? 0;

			return player;
		}

		private void BindPlayer() {
			if (_player == null || _playerBound)
				return;

			_playerBound = true;
			_player.OnState.AddListener(OnPlayerState);
			_player.OnStream.AddListener(OnPlayerStream);

			if (_player is IVideoPlayerDetails details)
				details.OnMetadata.AddListener(OnPlayerStream);

			if (_player is IVideoPlayerVideo video)
				video.OnTexture.AddListener(OnPlayerTexture);
		}

		private void UnbindPlayer() {
			if (_player == null || !_playerBound)
				return;

			_playerBound = false;
			_player.OnState.RemoveListener(OnPlayerState);
			_player.OnStream.RemoveListener(OnPlayerStream);

			if (_player is IVideoPlayerDetails details)
				details.OnMetadata.RemoveListener(OnPlayerStream);

			if (_player is IVideoPlayerVideo video)
				video.OnTexture.RemoveListener(OnPlayerTexture);
		}

		private void OnPlayersChanged(IVideoPlayer player)
			=> Invalidate();

		private void OnPlayerState(IVideoPlayer player, State state)
			=> Invalidate();

		private void OnPlayerStream(IVideoPlayer player)
			=> Invalidate();

		private void OnPlayerTexture(IVideoPlayer player, Texture2D texture)
			=> Invalidate();

		#endregion

		#region Layout

		private UiNode Surface() {
			var children = new List<UiNode>(8) { Video() };

			if (_player == null) {
				children.Add(Empty());

				return Plate(children);
			}

			var top = Overlay(TopGradient(), "top-left");

			if (top != null)
				children.Add(top);

			var bottom = Overlay(BottomGradient(), "lower-left");

			if (bottom != null)
				children.Add(bottom);

			children.Add(Header());

			var center = Busy ? null : Center();

			if (center != null)
				children.Add(center);

			var spinner = Busy ? Spinner() : null;

			if (spinner != null)
				children.Add(spinner);

			var bar = BottomBar();

			if (bar != null)
				children.Add(bar);

			return Plate(children);
		}

		/// <summary>
		/// Full-size overlay: the content is placed inside by its own alignment, which is how the
		/// prefab stacks the gradients, the header and the bars over the video.
		/// </summary>
		private static UiNode Overlay(UiNode content, string align)
			=> content == null
				? null
				: Ui.Element(
					"column",
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("align", align),
						("raycast", false)
					),
					content
				);

		/// <summary>
		/// The plate of the player: black, rounded like the card, clipping its overlays. It also owns
		/// the idle tracking of the page: the chrome fades while the pointer rests, and any movement
		/// brings it back. It stays raycastable so the pointer still reaches the page when hidden.
		/// </summary>
		private static UiNode Plate(IEnumerable<UiNode> children) {
			var nodes = new List<UiNode>(2) { Backdrop() };
			nodes.AddRange(children);

			return Ui.Element(
				"panel",
				Ui.Props(
					("style", VideoPlayerStyles.PLATE),
					("width", "fill"),
					("height", "fill"),
					("idle", true)
				),
				nodes
			);
		}

		/// <summary>
		/// Black layer under everything: the player keeps its backdrop even when it holds no media at
		/// all, so the page never falls back on the light surface of the card.
		/// </summary>
		private static UiNode Backdrop()
			=> Ui.Element(
				"panel",
				Ui.Props(
					("width", "fill"),
					("height", "fill"),
					("background", "black"),
					("raycast", false)
				),
				(IEnumerable<UiNode>)null
			);

		private UiNode Video()
			=> Ui.Element(
				"raw",
				Ui.Props(
					("width", "fill"),
					("height", "fill"),
					("ratio-fit", true),
					("material", VideoMaterial()),
					("raycast", true),
					("texture", new Func<Texture>(CurrentTexture))
				)
			);

		/// <summary>
		/// Shade drawn over the video under the header (<c>gradient_tb</c>, 250 px).
		/// </summary>
		private UiNode TopGradient()
			=> Gradient("ui:textures/gradient_tb.png");

		/// <summary>
		/// Shade drawn over the video under the bar (<c>gradient_bt</c>, 250 px).
		/// </summary>
		private UiNode BottomGradient()
			=> Gradient("ui:textures/gradient_bt.png");

		private UiNode Gradient(string path) {
			var sprite = Client.GetAsset<Sprite>(path);

			if (!sprite)
				return null;

			return Ui.Element(
				"raw",
				Ui.Props(
					("width", "fill"),
					("height", "@number/video-height-shade"),
					("texture", sprite.texture),
					("color", "@color/video-shade"),
					("raycast", false),
					("hide-on-idle", "@number/video-delay-chrome"),
					("keep-visible", KeepChrome)
				)
			);
		}

		private UiNode Header()
			=> Ui.Element(
				"column",
				Ui.Props(
					("width", "fill"),
					("height", "fill"),
					("align", "top-left"),
					("padding", "@dimen/video-edge-header"),
					("gap", 0),
					("hide-on-idle", "@number/video-delay-chrome"),
					("keep-visible", KeepChrome),
					("raycast", false)
				),
				Ui.Row(
					Ui.Props(
						("width", "fill"),
						("height", "auto"),
						("gap", "@dimen/gap"),
						("align", "middle-left"),
						("background", "transparent"),
						("raycast", true),
						("idle-hot", true)
					),
					Ui.Column(
						Ui.Props(
							("width", "fill"),
							("height", "auto"),
							("gap", "@dimen/gap"),
							("align", "middle-left")
						),
						TitleNode(),
						SubtitleNode()
					),
					Actions()
				)
			);

		private UiNode TitleNode() {
			var title = (_player as IVideoPlayerDetails)?.Title;

			return Ui.Text(
				string.IsNullOrEmpty(title)
					? "@localizations/video_player.no_title"
					: "@localizations/video_player.title",
				Ui.Props(
					("style", VideoPlayerStyles.TITLE),
					("width", "fill"),
					("args", new object[] { title })
				)
			);
		}

		private UiNode SubtitleNode() {
			var subtitle = (_player as IVideoPlayerDetails)?.Subtitle;

			return Ui.Text(
				string.IsNullOrEmpty(subtitle)
					? "@localizations/video_player.no_subtitle"
					: "@localizations/video_player.subtitle",
				Ui.Props(
					("style", VideoPlayerStyles.SUBTITLE),
					("width", "fill"),
					("args", new object[] { subtitle })
				)
			);
		}

		private UiNode Actions() {
			var nodes = new List<UiNode>(4);

			if (CanControl)
				nodes.Add(
					UiLayout.HeaderIconAction(
						"icons/search.png",
						OpenSearch,
						VideoPlayerStyles.ACTION_SIZE,
						VideoPlayerStyles.ACTION_ICON,
						VideoPlayerStyles.ACTION_PADDING
					)
				);

			if (QualityFormats.Length > 1 || TrackCount(VideoTracks) > 1)
				nodes.Add(Action("quality_track", OpenQualities));

			if (TrackCount(AudioTracks) > 1)
				nodes.Add(TrackAction(AudioTracks, "audio_track", "video_player.options.audio", false));

			if (TrackCount(SubtitleTracks) > 0)
				nodes.Add(TrackAction(SubtitleTracks, "subtitles_track", "video_player.options.subtitles"));

			return Ui.Row(
				Ui.Props(
					("width", "auto"),
					("height", "auto"),
					("gap", "@dimen/gap"),
					("align", "middle-right")
				),
				nodes.ToArray()
			);
		}

		/// <summary>Header action of one track list: it opens the modal that lists it.</summary>
		private UiNode TrackAction(ITrack track, string icon, string title, bool none = true)
			=> Action(icon, () => OpenTracks(track, title, none));

		/// <summary>Header action of an icon living in the assets of this mod (<c>ui/icons/…</c>).</summary>
		private static UiNode Action(string icon, Action onPress)
			=> UiLayout.HeaderIconAction(
				Client.GetAsset<Sprite>($"ui:icons/{icon}.png"),
				onPress,
				VideoPlayerStyles.ACTION_SIZE,
				VideoPlayerStyles.ACTION_ICON,
				VideoPlayerStyles.ACTION_PADDING
			);

		private ITrack VideoTracks
			=> _player is IVideoPlayerVideo video ? video.VideoTracks : null;

		private ITrack AudioTracks
			=> _player is IVideoPlayerAudio audio ? audio.AudioTracks : null;

		private ITrack SubtitleTracks
			=> _player is IVideoPlayerSubtitles subtitles ? subtitles.SubtitleTracks : null;

		private static int TrackCount(ITrack track)
			=> track?.Names?.Count ?? 0;

		/// <summary>
		/// Video formats of the resolved media, lowest resolution first. Only one of them is decoded at a time,
		/// so this is the list of the qualities that can be opened; a direct url has none.
		/// </summary>
		private IVideo[] QualityFormats
			=> (_player as IVideoPlayerSource)?.Resolve?.Format?
				.Where(format => format is IVideo)
				.Select(format => (IVideo)format)
				.OrderBy(video => video.Resolution.y)
				.ThenBy(video => video.Bitrate)
				.ToArray() ?? Array.Empty<IVideo>();

		/// <summary>The resolved media the quality list belongs to, and the quality picked for it (-1 = best).</summary>
		private IResolve _resolve;
		private float _pickedQuality = -1f;

		/// <summary>
		/// Opens the modal of the qualities: the formats of the resolve when the media comes from a resolved
		/// source (a stream carries all its qualities there, the container only the decoded one), otherwise the
		/// video streams of the container.
		/// </summary>
		private void OpenQualities() {
			var formats = QualityFormats;

			if (formats.Length > 1) {
				OpenFormats(formats);
				return;
			}

			OpenTracks(VideoTracks, "video_player.options.video", false);
		}

		private void OpenFormats(IVideo[] formats) {
			var source = _player as IVideoPlayerSource;
			var resolve = source?.Resolve;
			var menu = _context?.Tab?.Menu;
			var builder = resolve != null && menu != null ? Client.UiAPI.MakeModal(menu) : null;

			if (builder == null)
				return;

			var current = CurrentQuality(resolve);
			var options = new Dictionary<string, string[]>(formats.Length);

			for (var index = 0; index < formats.Length; index++) {
				var format = formats[index];
				var label = FormatLabel(format);

				options[index.ToString()] = Mathf.Approximately(format.Quality, current)
					? new[] { "video_player.options.current", label }
					: new[] { "video_player.title", label };
			}

			builder.SetTitle("video_player.options.video");
			builder.SetClosable(true);
			builder.SetContent("empty");
			builder.SetOptions(
				key => {
					if (!int.TryParse(key, out var index) || index < 0 || index >= formats.Length)
						return;

					_pickedQuality = formats[index].Quality;
					source.Play(resolve, _pickedQuality);
				},
				options
			);

			var modal = builder.Build();
			modal.OnClose.AddListener(() => modal.Dispose());
			modal.Show();
		}

		/// <summary>Quality currently played: the picked one, or the best format of the resolve.</summary>
		private float CurrentQuality(IResolve resolve) {
			if (_pickedQuality > 0f)
				return _pickedQuality;

			var (video, _) = resolve.FindQuality();

			return video?.Quality ?? -1f;
		}

		private static string FormatLabel(IVideo video) {
			var name = video.Resolution.y > 0
				? $"{video.Resolution.x}x{video.Resolution.y}"
				: $"{video.Quality:0.##}p";

			return string.IsNullOrEmpty(video.VideoCodec) ? name : $"{name} · {video.VideoCodec}";
		}

		/// <summary>
		/// Opens the modal of a track list through the API of the UI mod, the same way the settings dropdowns do:
		/// one row per track (the current one marked), plus a "None" row when <paramref name="none"/> is set. The
		/// video quality and the audio cannot be disabled: another track is always decoded. Picking a row switches
		/// the track and closes the modal; <c>ITrack.Selected</c> is -1 when no track is decoded (subtitles only).
		/// </summary>
		private void OpenTracks(ITrack track, string title, bool none) {
			var count = TrackCount(track);
			var menu = _context?.Tab?.Menu;
			var builder = count > 0 && menu != null ? Client.UiAPI.MakeModal(menu) : null;

			if (builder == null)
				return;

			var options = new Dictionary<string, string[]>(count + 1);

			for (var index = 0; index < count; index++) {
				var name = track.Names[index];
				var label = string.IsNullOrEmpty(name) ? $"{index + 1}" : name;

				options[index.ToString()] = track.Selected == index
					? new[] { "video_player.options.current", label }
					: new[] { "video_player.title", label };
			}

			if (none)
				options[NoTrackKey] = track.Selected < 0
					? new[] { "video_player.options.no_track_current" }
					: new[] { "video_player.options.no_track" };

			builder.SetTitle(title);
			builder.SetClosable(true);
			builder.SetContent("empty");
			builder.SetOptions(key => PickTrack(track, key), options);

			var modal = builder.Build();
			modal.OnClose.AddListener(() => modal.Dispose());
			modal.Show();
		}

		/// <summary>Key of the "None" row of a track modal: it disables the current stream.</summary>
		private const string NoTrackKey = "none";

		private void PickTrack(ITrack track, string key) {
			if (key == NoTrackKey) {
				SelectTrack(track, -1);
				return;
			}

			if (int.TryParse(key, out var index))
				SelectTrack(track, index);
		}

		private void SelectTrack(ITrack track, int index) {
			if (index < -1 || index >= TrackCount(track) || track.Selected == index)
				return;

			track.Selected = index;
			Invalidate();
		}

		private UiNode Center()
			=> Ui.Element(
				"column",
				Ui.Props(
					("width", "fill"),
					("height", "fill"),
					("align", "middle-center"),
					("raycast", false)
				),
				Ui.Button(
					Ui.Props(
						("style", VideoPlayerStyles.CENTER),
						("onPress", new Action(Toggle)),
						("hide-on-idle", "@number/video-delay-center"),
						("keep-visible", KeepChrome),
						("idle-hot", true)
					),
					Ui.Image(
						IsPlaying(CurrentState) ? "icons/pause.png" : "icons/play_arrow.png",
						Ui.Props(
							("width", "@number/video-size-center-icon"),
							("height", "@number/video-size-center-icon"),
							("aspect", true),
							("align", "middle-center"),
							("color", "@color/on-accent"),
							("raycast", false)
						)
					)
				)
			);

		private UiNode Spinner() {
			var sprite = SpinnerSprite();

			if (!sprite)
				return null;

			return Ui.Element(
				"column",
				Ui.Props(
					("width", "fill"),
					("height", "fill"),
					("align", "middle-center"),
					("raycast", false)
				),
				Ui.Image(
					sprite,
					Ui.Props(
						("width", "@number/height-item"),
						("height", "@number/height-item"),
						("aspect", true),
						("sheet", sprite),
						("fps", 30f)
					)
				)
			);
		}

		/// <summary>
		/// State shown when no player exists at all: the same block as the empty states of the search
		/// page (a big icon over the message), lit for a dark backdrop.
		/// </summary>
		private static UiNode Empty()
			=> Ui.Element(
				"column",
				Ui.Props(("style", UiLayout.STATE_STYLE)),
				Ui.Image("icons/play_arrow.png", Ui.Props(("style", UiLayout.STATE_ICON_STYLE))),
				Ui.Text(
					"@localizations/video_player.no_player",
					Ui.Props(
						("style", UiLayout.STATE_LABEL_STYLE),
						("color", "@color/text-strong")
					)
				)
			);

		#endregion

		#region Bottom bar

		private UiNode BottomBar()
			=> Mode switch {
				PlayType.Media => MediaBar(),
				PlayType.Stream => LiveBar(),
				_ => NoneBar()
			};

		/// <summary>
		/// Bar of a media with a duration: elapsed time, seek bar and total.
		/// </summary>
		private UiNode MediaBar()
			=> BarOverlay(
				Ui.Row(
					Ui.Props(
						("width", "fill"),
						("height", "@number/height-input"),
						("gap", "@dimen/gap-lg"),
						("align", "middle-left"),
						("background", "transparent"),
						("raycast", true),
						("idle-hot", true)
					),
					TimeText(() => FormatTime(Elapsed())),
					SeekBar(),
					TimeText(() => FormatTime(Duration()))
				)
			);

		private UiNode SeekBar()
			=> Ui.Element(
				"slider",
				Ui.Props(
					("style", VideoPlayerStyles.SEEK),
					("width", "fill"),
					("value", new Func<float>(SeekValue)),
					("onChanged", new Action<float>(OnSeek)),
					("disabled", _player == null)
				)
			);

		/// <summary>
		/// Bar of a live stream: no duration, hence no seek bar, only the elapsed clock and the badge.
		/// </summary>
		private UiNode LiveBar()
			=> BarOverlay(
				Ui.Row(
					Ui.Props(
						("width", "fill"),
						("height", "@number/height-input"),
						("gap", "@dimen/gap-lg"),
						("align", "middle-left"),
						("background", "transparent"),
						("raycast", true),
						("idle-hot", true)
					),
					TimeText(() => FormatTime(Elapsed())),
					Ui.Spacer(),
					LiveBadge()
				)
			);

		/// <summary>
		/// Bar of a player holding no media (<see cref="PlayType.None"/>): nothing but the height the
		/// other bars take, so switching mode never resizes the video.
		/// </summary>
		private UiNode NoneBar()
			=> BarOverlay(
				Ui.Element(
					"panel",
					Ui.Props(
						("width", "fill"),
						("height", "@number/height-input"),
						("background", "transparent"),
						("raycast", true),
						("idle-hot", true)
					),
					(IEnumerable<UiNode>)null
				)
			);

		/// <summary>
		/// Anchors the bar on the bottom of the video with the insets of the prefab: 32 px on each side
		/// and 32 px under it.
		/// </summary>
		private UiNode BarOverlay(UiNode row)
			=> Ui.Element(
				"column",
				Ui.Props(
					("width", "fill"),
					("height", "fill"),
					("align", "lower-left"),
					("padding", "@dimen/video-edge-bar"),
					("gap", 0),
					("hide-on-idle", "@number/video-delay-chrome"),
					("keep-visible", KeepChrome),
					("raycast", false)
				),
				row
			);

		private static UiNode LiveBadge()
			=> Ui.Element(
				"panel",
				Ui.Props(
					("style", VideoPlayerStyles.BADGE),
					("raycast", false)
				),
				Ui.Text(
					"@localizations/video_player.live",
					Ui.Props(
						("style", VideoPlayerStyles.TIME),
						("color", "@color/on-accent"),
						("align", "middle-center"),
						("raycast", false)
					)
				)
			);

		private static UiNode TimeText(Func<string> provider)
			=> Ui.Element(
				"live",
				Ui.Props(
					("style", VideoPlayerStyles.TIME),
					("width", "@number/height-control"),
					("height", "@number/height-input"),
					("provider", provider),
					("interval", 0.1f),
					("align", "middle-center")
				)
			);

		#endregion

		#region Playback

		private State CurrentState
			=> _player?.State ?? State.Stopped;

		private PlayType Mode
			=> _player is IVideoPlayerDetails details ? details.Type : PlayType.None;

		private bool Busy
			=> _player != null && CurrentState is State.Seeking or State.Buffering or State.Stalled;

		private bool CanControl
			=> _player is IVideoPlayerControl control && !control.IsReadonly;

		private static bool IsPlaying(State state)
			=> state is State.Playing or State.Seeking or State.Buffering or State.Stalled;

		/// <summary>
		/// The chrome of the page only fades while the video plays: a paused playback keeps its bars and
		/// its play button on screen so it can be resumed, exactly like the legacy component.
		/// </summary>
		private Func<bool> KeepChrome
			=> new(() => !IsPlaying(CurrentState));

		private string TitleText()
			=> (_player as IVideoPlayerDetails)?.Title;

		private string Subtitle()
			=> (_player as IVideoPlayerDetails)?.Subtitle;

		private double Elapsed()
			=> _player?.Time ?? 0d;

		private double Duration()
			=> _player?.Duration ?? 0d;

		private Texture CurrentTexture()
			=> _player is IVideoPlayerVideo video ? video.Texture : null;

		private static string FormatTime(double time) {
			if (double.IsNaN(time) || double.IsInfinity(time) || time < 0d)
				time = 0d;

			var span = TimeSpan.FromSeconds(time);
			var key = span.Hours > 0 && LanguageManager.Has("video_player.progress.hours")
				? "video_player.progress.hours"
				: "video_player.progress";

			return LanguageManager.Get(
				key,
				new object[] {
					$"{span.Hours:D2}",
					$"{span.Minutes:D2}",
					$"{span.Seconds:D2}",
					$"{span.Milliseconds:D2}"
				}
			);
		}

		private float SeekValue() {
			if (_seeking && Time.unscaledTime < _seekUntil)
				return _seekValue;

			var player = _player;
			if (player == null)
				return 0f;

			var progress = player.Progress;

			return double.IsNaN(progress) ? 0f : Mathf.Clamp01((float)progress);
		}

		private void OnSeek(float value) {
			_seeking = true;
			_seekValue = Mathf.Clamp01(value);
			_seekUntil = Time.unscaledTime + SeekHold;

			var player = _player;
			if (player == null)
				return;

			var duration = player.Duration;

			if (double.IsNaN(duration) || duration <= 0d)
				return;

			player.Time = duration * _seekValue;
		}

		private void Toggle() {
			var player = _player;
			if (player == null)
				return;

			if (player.State == State.Paused)
				player.Resume();
			else
				player.Pause();

			Invalidate();
		}

		private void OpenSearch()
	  		=> Context?.Tab?.Navigate(VideoSearchPage.GetStaticKey(), ("video", _selected));

		#endregion

		#region Assets

		private Material VideoMaterial() {
			if (_material)
				return _material;

			var source = Client.GetAsset<Material>("ui:materials/video_texture.mat");

			if (!source)
				return null;

			_material = UnityEngine.Object.Instantiate(source);
			_material.name = source.name;

			return _material;
		}

		private Sprite SpinnerSprite()
			=> _spinner ? _spinner : _spinner = Client.GetAsset<Sprite>("ui:icons/loading.png");

		#endregion
	}
}
