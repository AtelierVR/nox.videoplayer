namespace Nox.VideoPlayer {
	public interface IVideoPlayerSubtitles {
		/// <summary>
		/// The subtitle tracks of the current media, and the one being decoded.
		/// </summary>
		public ITrack SubtitleTracks { get; }
	}
}
