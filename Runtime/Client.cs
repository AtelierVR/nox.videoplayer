using System;
using Cysharp.Threading.Tasks;
using Nox.CCK.Mods.Cores;
using Nox.CCK.Mods.Events;
using Nox.CCK.Mods.Initializers;
using Nox.CCK.Utils;
using Nox.UI;
using Nox.UI.Declarative;
using Nox.UI.Widgets;
using Nox.VideoPlayer.Runtime.Clients;

namespace Nox.VideoPlayer.Runtime {
	public class Client : IClientModInitializer {
		internal static IUiAPI UiAPI
			=> Main.Instance.CoreAPI.ModAPI
				.GetMod("ui")
				.GetInstance<IUiAPI>();

		public static T GetAsset<T>(ResourceIdentifier path) where T : UnityEngine.Object
			=> Instance.CoreAPI.AssetAPI.GetAsset<T>(path);

		public static UniTask<T> GetAssetAsync<T>(ResourceIdentifier path) where T : UnityEngine.Object
			=> Main.Instance.CoreAPI.AssetAPI.GetAssetAsync<T>(path);

		private EventSubscription[] _events = Array.Empty<EventSubscription>();
		private static uint[] _documents = Array.Empty<uint>();

		internal static IWidgetGenerator Widget;


		internal static Client Instance;
		internal IClientModCoreAPI CoreAPI;

		public void OnInitializeClient(IClientModCoreAPI api) {
			Instance = this;
			CoreAPI = api;

			var documents = UiAPI?.Documents;
			if (documents != null) {
				Widget = VideoPlayerWidget.Generator();
				_documents = new[] {
					documents.Register(new DocumentGenerator(VideoPlayerDocument.Create)),
					documents.Register(new DocumentGenerator(VideoSearchDocument.Create)),
					documents.Register(Widget)
				};
			}

			_events = new[] {
				CoreAPI.EventAPI.Subscribe("video_player_registered", _ => Changed()),
				CoreAPI.EventAPI.Subscribe("video_player_unregistered", _ => Changed())
			};
		}

		private static void Changed()
			=> Widget?.Changed.Invoke();

		public void OnDisposeClient() {

			foreach (var document in _documents)
				UiAPI?.Documents?.Unregister(document);
			foreach (var e in _events)
				CoreAPI.EventAPI.Unsubscribe(e);
			_events = Array.Empty<EventSubscription>();
			CoreAPI = null;
			Instance = null;
		}
	}
}
