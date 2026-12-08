using Nox.CCK.Theme;
using Nox.UI.Declarative;
using UnityEngine;

namespace Nox.VideoPlayer.Runtime.Clients {
	/// <summary>
	/// Stylesheet of the video player page. It is scoped to the document root (see <see cref="Ui.Styled"/>)
	/// so its tokens are resolved for the whole page, and every value that already exists in the theme
	/// is referenced through its token instead of being repeated here.
	/// </summary>
	internal static class VideoPlayerStyles {
		/// <summary>Reference of the style, as written in the nodes.</summary>
		public const string PLATE    = "@style/video-plate";
		public const string CENTER   = "@style/video-center";
		public const string BADGE    = "@style/video-badge";
		public const string SEEK     = "@style/video-seek";
		public const string TITLE    = "@style/video-title";
		public const string SUBTITLE = "@style/video-subtitle";
		public const string TIME     = "@style/video-time";
		public const string SECTION  = "@style/video-section";

		/// <summary>Size of a header action button (VR target), shared by the page actions.</summary>
		public const string ACTION_SIZE    = "@number/height-icon";
		public const string ACTION_ICON    = "@number/size-icon-action";
		public const string ACTION_PADDING = "@dimen/gap-sm";

		private static UiStyleSheet _sheet;

		public static UiStyleSheet Sheet
			=> _sheet != null
				? _sheet
				: _sheet = Build();

		/// <summary>
		/// Key of a style inside a sheet: the <c>@</c> only marks a reference in a node, the sheet stores
		/// the bare key (this is what <c>UiStyles.TryResolveStyle</c> looks up).
		/// </summary>
		private static string Key(string reference)
			=> reference.Length > 0 && reference[0] == UiStyles.PREFIX
				? reference.Substring(1)
				: reference;

		private static UiStyleSheet Build() {
			var sheet = ScriptableObject.CreateInstance<UiStyleSheet>();
			sheet.name      = "[Video Player Stylesheet]";
			sheet.hideFlags = HideFlags.DontSave;

			// Only what the theme does not already describe.
			sheet.Set("number/video-height-track", 8f);
			sheet.Set("number/video-size-center-icon", 112f);
			sheet.Set("number/video-height-badge", 28f);
			sheet.Set("number/video-height-shade", 250f);
			sheet.Set("number/video-size-title", 36f);
			sheet.Set("number/video-delay-chrome", 2f);
			sheet.Set("number/video-delay-center", 0.35f);
			sheet.Set("number/video-ppu-track", 30f);

			// Insets of the overlays: the header is 32 px inside the video, the bars 32 px on each side
			// and 32 px above the bottom edge.
			sheet.Set("dimen/video-edge-header", "32,32,32,0");
			sheet.Set("dimen/video-edge-bar", "32,0,32,32");

			sheet.Set("color/video-live", new Color(0.92156863f, 0.015686275f, 0f, 1f));
			sheet.Set("color/video-shade", new Color(0f, 0f, 0f, 0.7529412f));

			// Solid backdrop of the player: the shape of the panel is drawn with the background tint and
			// clips the overlays, so the video area stays black even without any frame to display.
			sheet.SetStyle(
				Key(PLATE),
				("src", "@drawable/panel"),
				("slice", "true"),
				("ppu", "@number/ppu-lg"),
				("background", "black"),
				("mask", "true"),
				("raycast", "true")
			);

			sheet.SetStyle(
				Key(CENTER),
				("src", "textures/circle_large.png"),
				("background", "@color/control"),
				("hover", "@color/control-active"),
				("pressed", "@color/control-pressed"),
				("press-fill", "@color/accent-wash"),
				("width", "@number/width-action"),
				("height", "@number/width-action")
			);

			sheet.SetStyle(
				Key(BADGE),
				("src", "@drawable/panel"),
				("slice", "true"),
				("ppu", "@number/ppu-xs"),
				("background", "@color/video-live"),
				("width", "@number/height-control"),
				("height", "@number/video-height-badge"),
				("align", "middle-center")
			);

			sheet.SetStyle(
				Key(SEEK),
				("height", "@number/height-input"),
				("track-height", "@number/video-height-track"),
				("track-src", "@drawable/panel"),
				("fill-src", "@drawable/panel"),
				("ppu", "@number/video-ppu-track"),
				("background", "@color/switch-off"),
				("fill", "@color/accent")
			);

			sheet.SetStyle(
				Key(TITLE),
				("size", "@number/video-size-title"),
				("color", "@color/on-accent")
			);

			sheet.SetStyle(
				Key(SUBTITLE),
				("size", "@number/size-caption"),
				("color", "@color/text-disabled")
			);

			sheet.SetStyle(
				Key(TIME),
				("size", "@number/size-caption"),
				("color", "@color/knob")
			);

			sheet.SetStyle(
				Key(SECTION),
				("size", "@number/size-caption"),
				("color", "@color/text-disabled")
			);

			return sheet;
		}
	}
}
