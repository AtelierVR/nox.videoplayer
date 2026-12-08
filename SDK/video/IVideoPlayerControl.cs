namespace Nox.VideoPlayer {
	/// <summary>
	/// Permission surface of a video player: whether the local user is allowed to change
	/// the current media (set a new url / search a new video). Defined by the world or a
	/// script.
	/// </summary>
	public interface IVideoPlayerControl {
		/// <summary>
		/// When true, the local user cannot change the video: no new url, no search.
		/// </summary>
		bool IsReadonly { get; }
	}

	/// <summary>
	/// Source surface of a video player: the last launched url, and the ability to open
	/// an already resolved media (used by the search page to play a selected result).
	/// </summary>
	public interface IVideoPlayerSource {
		/// <summary>
		/// The last launched url. Setting it plays the new media.
		/// </summary>
		string Url { get; set; }

		/// <summary>
		/// The media opened from a resolved source, with all its formats, or <c>null</c> when the media
		/// was opened from a direct url (nothing to pick from). Only one flux of the resolve is decoded
		/// at a time, so this is where the other qualities of the media are listed.
		/// </summary>
		IResolve Resolve { get; }

		/// <summary>
		/// Play an already resolved media at the best compatible quality.
		/// </summary>
		void Play(IResolve resolve);

		/// <summary>
		/// Play an already resolved media at the given quality (the <see cref="IFormat.Quality"/> of one of
		/// its formats): the media is opened again on that flux.
		/// </summary>
		void Play(IResolve resolve, float quality);
	}
}
