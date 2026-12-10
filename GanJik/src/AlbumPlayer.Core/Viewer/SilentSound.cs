namespace AlbumPlayer.Core;

/// <summary>
/// A sound file with nothing in it. The player is given it beside every file, so there is always a sound track:
/// the speaker, once open, is then not closed at a photo or a moving picture and opened again at the next video
/// (opening it takes up to a second in some drivers, and the next file waits for it).
/// </summary>
public static class SilentSound {
    public const string FileName = "silence-1.wav";

    /// <summary>A WAV file of silence: 48 kHz, two channels, 16 bits.</summary>
    public static byte[] Wav(double seconds) {
        const int rate = 48000, channels = 2, bytesPerSample = 2;
        int frames = Math.Max(1, (int)Math.Round(rate * seconds)), data = frames * channels * bytesPerSample;
        byte[] file = new byte[44 + data];
        void Text(int at, string value) { for (int i = 0; i < value.Length; i++) file[at + i] = (byte)value[i]; }
        void Int(int at, int value) { file[at] = (byte)value; file[at + 1] = (byte)(value >> 8); file[at + 2] = (byte)(value >> 16); file[at + 3] = (byte)(value >> 24); }
        void Short(int at, int value) { file[at] = (byte)value; file[at + 1] = (byte)(value >> 8); }
        Text(0, "RIFF"); Int(4, 36 + data); Text(8, "WAVE");
        Text(12, "fmt "); Int(16, 16); Short(20, 1); Short(22, channels); Int(24, rate); Int(28, rate * channels * bytesPerSample);
        Short(32, channels * bytesPerSample); Short(34, bytesPerSample * 8);
        Text(36, "data"); Int(40, data);
        return file;
    }
}
