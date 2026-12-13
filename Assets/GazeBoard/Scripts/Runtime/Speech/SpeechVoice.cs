namespace GazeBoard.Speech
{
    /// <summary>The voices the user can choose between in Settings.</summary>
    public enum SpeechVoice
    {
        Male = 0,
        Female = 1,
    }

    /// <summary>
    /// The Wit.ai voice behind each choice. Every board phrase is baked once per voice, so both
    /// speak offline; a change here needs the phrases baked again.
    /// </summary>
    public static class SpeechVoices
    {
        public static readonly SpeechVoice[] All = { SpeechVoice.Male, SpeechVoice.Female };

        /// <summary>The voice name the Wit.ai speech API takes.</summary>
        public static string WitName(SpeechVoice voice) => voice == SpeechVoice.Female ? "wit$Rebecca" : "wit$Cooper";

        /// <summary>The word shown on the Settings tile.</summary>
        public static string Label(SpeechVoice voice) => voice == SpeechVoice.Female ? "Female" : "Male";

        public static SpeechVoice Next(SpeechVoice voice) => voice == SpeechVoice.Male ? SpeechVoice.Female : SpeechVoice.Male;

        /// <summary>A stored number back to a voice; anything unknown is the default voice.</summary>
        public static SpeechVoice FromStored(int value) => value == (int)SpeechVoice.Female ? SpeechVoice.Female : SpeechVoice.Male;
    }
}
