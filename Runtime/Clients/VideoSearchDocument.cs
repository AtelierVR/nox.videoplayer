using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.CCK.VideoPlayer;
using Nox.UI.Declarative;
using Nox.UI.Declarative.Layouts;
using Nox.VideoPlayer.Runtime.Base;
using Nox.VideoPlayer.Runtime.Helpers;
using UnityEngine;
using CCKResolver = Nox.CCK.VideoPlayer.VideoPlayerResolver;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.VideoPlayer.Runtime.Clients {
	/// <summary>
	/// Declarative search page of a video player: a query field with its results on the left, the details of
	/// the picked result and its Play button on the right. A direct media (a file or a streaming url, see the
	/// media patterns of <see cref="Nox.VideoPlayer.Runtime.Helpers.VideoPlayerResolver"/>) is never searched:
	/// it becomes the single result of the page and is opened as is, which is what the player does with it.
	/// </summary>
	public sealed class VideoSearchDocument : UiDocument {
		internal VideoSearchDocument(IContext context) : base(context) { }

		public static string GetStaticKey()
			=> "video_search";

		internal static IDocument Create(IContext context)
		  => context?.Path == GetStaticKey()
			  ? new VideoSearchDocument(context).Build()
		   : null;

		public override string Path
			=> GetStaticKey();

		/// <summary>How many results are requested per search.</summary>
		private const uint SearchLimit = 20;

		private const string SEARCH_START = "@localizations/video_player.search.start";
		private const string SEARCH_SEARCHING = "@localizations/video_player.search.searching";
		private const string SEARCH_EMPTY = "@localizations/video_player.search.no_result";
		private const string SEARCH_NO_PLAYER = "@localizations/video_player.search.no_player";
		private const string SEARCH_FORBIDDEN = "@localizations/video_player.search.forbidden";
		private const string SEARCH_ERROR = "@localizations/video_player.search.error";

		private IContext _context;
		private Dictionary<string, object> _arguments = new();
		private int _selected;
		private IVideoPlayer _player;

		private string _query = string.Empty;
		private string _status = SEARCH_START;
		private bool _busy;
		private bool _direct;
		private IResolve _result;
		private readonly List<IResolve> _results = new();

		private CancellationTokenSource _search;

		public override UiNode Render(IContext context) {
			_context = context;
			ApplyArguments(context);
			Sync();

			return Ui.Styled(
				VideoPlayerStyles.Sheet,
				Ui.Row(
					Ui.Props(
						("gap", "@dimen/gap-xl"),
						("width", "fill"),
						("height", "fill")
					),
					SearchColumn(),
					DetailsColumn()
				)
			);
		}

		#region Lifecycle

		public override void Dispose() {
			CancelSearch();
			_context = null;
			_arguments = null;
			_player = null;
		}

		private void ApplyArguments(IContext context) {
			var arguments = context.Arguments;

			if (ReferenceEquals(_arguments, arguments))
				return;

			_arguments = arguments;

			var id = context.Get<int>("video", -1);

			if (id >= 0 && id != _selected) {
				_selected = id;
				_player = null;
			}
		}

		private void Sync() {
			if (VideoPlayerManager.VideoPlayers.Count <= 0) {
				_player = null;
				return;
			}

			_player ??= VideoPlayerManager.VideoPlayers.FirstOrDefault(player => player.GetId() == _selected)
				?? VideoPlayerManager.ActiveVideoPlayers.FirstOrDefault();

			if (_player != null)
				_selected = _player.GetId();
		}

		private bool CanControl
			=> _player is IVideoPlayerControl control && !control.IsReadonly;

		#endregion

		#region Search bar

		private UiNode SearchBar()
			=> Ui.Row(
				Ui.Props(("style", UiLayout.SEARCH_BAR_STYLE)),
				SearchField(),
				SubmitButton()
			);

		private UiNode SearchField() {
			var props = Ui.Props(
				("style", UiLayout.SEARCH_CONTROL_STYLE),
				("value", _query),
				("onChanged", new Action<string>(OnQueryChanged)),
				("onSubmit", new Action<string>(OnSubmit)),
				("width", "fill"),
				("padding", "@dimen/edge-list")
			);

			props["placeholder"] = "@localizations/video_player.search.placeholder";

			return Ui.Element("input", props, null);
		}

		private UiNode SubmitButton()
			=> Ui.Button(
				Ui.Props(
					("icon", _busy ? "icons/cancel.png" : "icons/search.png"),
					("onPress", new Action(OnSubmitPressed)),
					("style", UiLayout.SEARCH_CONTROL_STYLE),
					("width", SEARCH_BUTTON),
					("padding", 0)
				)
			);

		private void OnSubmitPressed() {
			if (!_busy) {
				OnSubmit(_query);
				return;
			}

			CancelSearch();
			_busy = false;
			Invalidate();
		}

		/// <summary>Keeps the text of the field without rebuilding the page (which would drop the focus).</summary>
		private void OnQueryChanged(string value)
			=> _query = value ?? string.Empty;

		private void OnSubmit(string query) {
			_query = (query ?? string.Empty).Trim();

			if (_query.Length == 0) {
				_results.Clear();
				_result = null;
				_direct = false;
				_status = SEARCH_START;
				Invalidate();
				return;
			}

			if (_player == null) {
				Fail(SEARCH_NO_PLAYER);
				return;
			}

			if (!CanControl) {
				Fail(SEARCH_FORBIDDEN);
				return;
			}

			if (IsDirectMedia(_query)) {
				ShowDirect(_query);
				Invalidate();
				return;
			}

			SearchAsync(_query).Forget();
		}

		private void Fail(string status) {
			_busy = false;
			_status = status;
			Invalidate();
		}

		/// <summary>A file or a streaming url: no handler can search it, it is opened as is.</summary>
		private static bool IsDirectMedia(string query)
			=> !string.IsNullOrWhiteSpace(query)
				&& Nox.VideoPlayer.Runtime.Helpers.VideoPlayerResolver.MediaRegexes.Any(regex => regex.IsMatch(query));

		private static bool LooksLikeUrl(string query)
			=> query.Contains("://", StringComparison.Ordinal);

		/// <summary>
		/// A full url or an explicit handler prefix is passed through; a free text is searched through the
		/// default (YouTube) handler, the only one able to turn a text into results.
		/// </summary>
		private static string NormalizeQuery(string query)
			=> LooksLikeUrl(query)
				|| query.StartsWith("youtube:", StringComparison.OrdinalIgnoreCase)
				|| query.StartsWith("twitch:", StringComparison.OrdinalIgnoreCase)
				|| query.StartsWith("search:", StringComparison.OrdinalIgnoreCase)
					? query
					: "youtube:" + query;

		private async UniTaskVoid SearchAsync(string query) {
			CancelSearch();
			_search = new CancellationTokenSource();

			_busy = true;
			_direct = false;
			_status = SEARCH_SEARCHING;
			Invalidate();

			var owns = _search;

			try {
				var options = new VideoFetchOptions {
					Query = NormalizeQuery(query),
					Limit = SearchLimit,
					Page = 0,
					Cancellation = owns,
				};

				var results = await CCKResolver.Resolve(_player, options);

				if (owns.IsCancellationRequested)
					return;

				var resolves = (results ?? Array.Empty<IResult>())
					.Where(result => result != null && !result.IsError)
					.SelectMany(result => result.Data ?? Array.Empty<IResolve>())
					.Where(resolve => resolve != null)
					.ToArray();

				if (resolves.Length == 0) {
					// A url the handlers could not extract is still playable as it is.
					if (LooksLikeUrl(query)) {
						ShowDirect(query);
					} else {
						Replace(null, SEARCH_EMPTY);
					}

					return;
				}

				Replace(resolves, null);
			} catch (OperationCanceledException) {
				return;
			} catch (Exception e) {
				Logger.LogError(e);
				Replace(null, SEARCH_ERROR);
			} finally {
				if (ReferenceEquals(_search, owns)) {
					_busy = false;
					Invalidate();
				}
			}
		}

		private void CancelSearch() {
			_search?.Cancel();
			_search?.Dispose();
			_search = null;
		}

		/// <summary>
		/// Replaces the results, and the message shown in their place when there is none: the previous results
		/// stay on screen while a new search runs, they are only dropped for a message or for new results.
		/// </summary>
		private void Replace(IResolve[] resolves, string status) {
			_results.Clear();
			_result = null;
			_status = status;

			if (resolves != null)
				_results.AddRange(resolves);
		}

		/// <summary>Shows a url as the single result of the page, without asking any handler.</summary>
		private void ShowDirect(string url) {
			_direct = true;
			_busy = false;

			var resolve = new Resolve {
				Id = url,
				Url = url,
				Title = FileName(url)
			};

			Replace(new IResolve[] { resolve }, null);
			_result = resolve;
		}

		private static string FileName(string url) {
			var path = url.Split('?')[0].Split('#')[0];
			var slash = path.LastIndexOf('/');

			return slash >= 0 && slash < path.Length - 1 ? path.Substring(slash + 1) : url;
		}

		#endregion

		#region Results

		/// <summary>
		/// Container of the search, like the one of the search page: no header, the bar of the query on top
		/// and the results below as a grid of video tiles. It takes all the room the details leave.
		/// </summary>
		private UiNode SearchColumn()
			=> UiLayout.Card(
				1f,
				SearchBar(),
				ResultsContent()
			);

		private UiNode ResultsContent() {
			if (_results.Count == 0)
				return State(_busy ? SEARCH_SEARCHING : _status ?? SEARCH_START);

			var tiles = new UiNode[_results.Count];

			for (var index = 0; index < _results.Count; index++)
				tiles[index] = ResultTile(_results[index]);

			return UiLayout.Body(
				Ui.Grid(
					Ui.Props(
						("gap", "@dimen/gap-lg"),
						("cell", new Vector2(CELL, CELL * 9f / 16f)),
						("min-cell", MIN_CELL),
						("ratio", 16f / 9f),
						("fit", true),
						("width", "fill"),
						("height", "auto")
					),
					tiles
				)
			);
		}

		/// <summary>Tile of a result: its thumbnail in 16/9 with its title on two lines at most, over a plate.</summary>
		private UiNode ResultTile(IResolve resolve) {
			var children = new List<UiNode>(2);
			var poster = BestThumbnailUrl(resolve);

			if (!string.IsNullOrEmpty(poster))
				children.Add(
					Ui.Image(
						poster,
						Ui.Props(
							("width", "fill"),
							("height", "fill"),
							("fit", "cover"),
							("inset", "-1,-1,-1,-1"),
							("raycast", false)
						)
					)
				);

			var label = Ui.Props(
				("style", UiLayout.TILE_TITLE_STYLE),
				("width", "fill"),
				("wrap", true),
				("lines", 2),
				("overflow", "ellipsis")
			);
			label["text"] = string.IsNullOrEmpty(resolve.Title) ? resolve.Url ?? "?" : resolve.Title;

			children.Add(
				Ui.Column(
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("align", "lower-left"),
						("gap", 0),
						("padding", "@dimen/gap"),
						("raycast", false)
					),
					Ui.Column(
						Ui.Props(
							("src", "@drawable/row"),
							("slice", true),
							("ppu", 10),
							("material", "@material/background"),
							("background", "white"),
							("width", "fill"),
							("height", "auto"),
							("gap", 0),
							("padding", "@dimen/edge-list"),
							("raycast", false)
						),
						Ui.Element("text", label, Array.Empty<UiNode>())
					)
				)
			);

			return Ui.Button(
				Ui.Props(
					("onPress", new Action(() => Select(resolve))),
					("style", UiLayout.TILE_STYLE),
					("width", "fill"),
					("height", "fill"),
					("padding", 0)
				),
				Ui.Element(
					"panel",
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("clip", true),
						("raycast", false)
					),
					children.ToArray()
				)
			);
		}

		private void Select(IResolve resolve) {
			_result = resolve;
			Invalidate();
		}

		#endregion

		#region Details

		/// <summary>Width of the details container, the profile column of the instance and world pages.</summary>
		private const float SIDE_WIDTH = 420f;

		/// <summary>Search button of the bar, and the cells of the results grid.</summary>
		private const float SEARCH_BUTTON = 50.7f;
		private const float CELL = 260f;
		private const float MIN_CELL = 260f;

		/// <summary>
		/// Container of the picked media: the profile card of the instance and world pages (its banner, the
		/// title and the subtitle), then the details of the media and the Play button. The avatar of the
		/// profile is never used: only its banner is.
		/// </summary>
		private UiNode DetailsColumn() {
			var resolve = _result;
			var props = UiLayout.FluidSurface();

			props["width"] = SIDE_WIDTH;
			props["height"] = "fill";
			props["padding"] = 0;
			props["gap"] = 0;
			props["align"] = "top-left";

			var profile = UiLayout.Profile(
				BestThumbnailUrl(resolve),
				null,
				Line("@localizations/video_player.search.detail.title", resolve?.Title, UiLayout.TITLE_STYLE),
				Line("@localizations/video_player.search.detail.subtitle", resolve?.Subtitle, UiLayout.CAPTION_STYLE)
			);

			profile.Props["height"] = "auto";

			return Ui.Column(
				props,
				profile,
				UiLayout.Body(
					Ui.Column(
						Ui.Props(
							("width", "fill"),
							("height", "auto"),
							("gap", "@dimen/gap-sm"),
							("align", "top-left")
						),
						Line(
							"@localizations/video_player.search.detail.format",
							FormatFormats(resolve),
							VideoPlayerStyles.SECTION
						),
						Line(
							"@localizations/video_player.search.detail.description",
							resolve?.Description,
							VideoPlayerStyles.SECTION
						)
					)
				),
				Ui.Column(
					Ui.Props(
						("width", "fill"),
						("height", "auto"),
						("padding", "@dimen/padding-md"),
						("align", "top-left")
					),
					Ui.Button(
						"@localizations/video_player.search.play",
						Play,
						Ui.Props(
							("style", UiLayout.PRIMARY_STYLE),
							("ppu", "@number/ppu-sm"),
							("width", "fill"),
							("height", "@number/height-control"),
							("disabled", resolve == null || !CanControl)
						)
					)
				)
			);
		}

		private static UiNode Line(string label, string value, string style) {
			var props = Ui.Props(
				("style", style),
				("width", "fill")
			);
			props["args"] = new object[] { string.IsNullOrEmpty(value) ? "-" : value };

			return Ui.Text(label, props);
		}

		/// <summary>Url of the largest thumbnail offered by a result, or null.</summary>
		private static string BestThumbnailUrl(IResolve resolve) {
			var thumbnails = resolve?.Thumbnails;

			if (thumbnails == null || thumbnails.Length == 0)
				return null;

			return thumbnails
				.Where(thumbnail => thumbnail != null && !string.IsNullOrEmpty(thumbnail.Url))
				.OrderByDescending(thumbnail => (long)thumbnail.Resolution.x * thumbnail.Resolution.y)
				.Select(thumbnail => thumbnail.Url)
				.FirstOrDefault();
		}

		private void Play() {
			if (_result == null || _player == null || !CanControl)
				return;

			if (_player is not IVideoPlayerSource source)
				return;

			if (_direct) {
				// Direct media: the player opens the url itself (see Player.Play), no resolve involved.
				source.Url = _result.Url;
			} else {
				source.Play(_result);
			}
		}

		/// <summary>
		/// Every quality offered by the result, not only the best one the player decodes: the heights of its
		/// video formats, then the framerate, codec and audio codec of the best of them.
		/// </summary>
		private static string FormatFormats(IResolve resolve) {
			if (resolve?.Format == null || resolve.Format.Length == 0)
				return null;

			var videos = resolve.Format
				.Where(format => format is IVideo)
				.Select(format => (IVideo)format)
				.OrderBy(format => format.Resolution.y)
				.ThenBy(format => format.Bitrate)
				.ToArray();

			var parts = new List<string>(4);

			if (videos.Length > 0)
				parts.Add(
					string.Join(
						" Â· ",
						videos
							.Select(format => format.Resolution.y > 0 ? $"{format.Resolution.y}p" : $"{format.Quality:0.##}p")
							.Distinct()
					)
				);

			var best = videos.LastOrDefault();

			if (best != null) {
				if (best.Framerate > 0)
					parts.Add($"{best.Framerate}fps");
				if (!string.IsNullOrEmpty(best.VideoCodec))
					parts.Add(best.VideoCodec);
			}

			var audio = resolve.Format
				.Where(format => format is IAudio)
				.Select(format => (IAudio)format)
				.OrderBy(format => format.AudioBitrate)
				.LastOrDefault();

			if (audio != null && !string.IsNullOrEmpty(audio.AudioCodec))
				parts.Add(audio.AudioCodec);

			return parts.Count > 0 ? string.Join(" Â· ", parts) : null;
		}

		#endregion

		private static UiNode State(string reference)
			=> Ui.Element(
				"column",
				Ui.Props(("style", UiLayout.STATE_STYLE)),
				Ui.Image("icons/explore.png", Ui.Props(("style", UiLayout.STATE_ICON_STYLE))),
				Ui.Text(reference, Ui.Props(("style", UiLayout.STATE_LABEL_STYLE), ("color", "@color/text-strong")))
			);
	}
}
