namespace Matinee.Core.Playback;

/// <summary>What the sound is mixed for. <see cref="Automatic"/>: the layout Windows and the device take, which can be a
/// film's surround sound even when only two speakers are behind it (some drivers, a virtual cable). <see cref="Stereo"/>:
/// always mixed down to two channels here. Saved by name.</summary>
public enum SpeakerMode { Automatic, Stereo }
