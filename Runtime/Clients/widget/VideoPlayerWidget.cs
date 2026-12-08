using System;
using System.Linq;
using Nox.UI.Declarative;
using Nox.UI.Widgets;
using Nox.VideoPlayer.Runtime.Helpers;
using UnityEngine;

namespace Nox.VideoPlayer.Runtime.Clients {
	public class VideoPlayerWidget : IWidgetDocument {
		public static string GetDefaultPath()
			=> "videoPlayer";

		public static IWidgetGenerator Generator()
			=> new WidgetGenerator(
				context => VideoPlayerManager.ActiveVideoPlayers.Any()
					? new VideoPlayerWidget(context)
					: null
			);

		private readonly IContext _context;

		public VideoPlayerWidget(IContext context)
			=> _context = context;

		public string Path
			=> GetDefaultPath();

		public Vector2Int Size
			=> new(2, 2);

		public int Priority
			=> 90;

		public INode Root
			=> Ui.Button(
				UiWidgetCard.Surface(OnClick),
				Ui.Element(
					"raw",
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("fit", "cover"),
						("raycast", false),
						("texture", new Func<Texture>(CurrentTexture))
					)
				),
				Ui.Column(
					Ui.Props(
						("width", "fill"),
						("height", "fill"),
						("align", "middle-center"),
						("raycast", false)
					),
					Ui.Image(
						"icons/play_arrow.png",
						Ui.Props(
							("width", "@number/size-icon-tile"),
							("height", "@number/size-icon-tile"),
							("aspect", true),
							("color", "@color/text"),
							("raycast", false)
						)
					)
				)
			);

		private static Texture CurrentTexture()
			=> VideoPlayerManager.ActiveVideoPlayers.FirstOrDefault() is IVideoPlayerVideo player
				? player.Texture
				: null;

		private void OnClick()
			=> _context?.Tab?.Navigate(VideoPlayerPage.GetStaticKey());
	}
}

