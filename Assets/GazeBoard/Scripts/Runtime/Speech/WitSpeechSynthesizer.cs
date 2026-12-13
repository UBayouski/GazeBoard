using System;
using System.IO;
using Meta.WitAi.TTS.Integrations;
using Meta.WitAi.TTS.Utilities;
using UnityEngine;

namespace GazeBoard.Speech
{
    /// <summary>
    /// Text-to-speech through the Meta Voice SDK (Wit.ai) TTSSpeaker already placed in the scene.
    /// Online for new text; phrases that were preloaded or cached on disk play offline.
    /// </summary>
    public sealed class WitSpeechSynthesizer : ISpeechSynthesizer
    {
        private const string Tag = "[GazeBoard.Speech]";
        private readonly TTSSpeaker _speaker;

        // Speed override in effect, or null at the preset's own speed. Baked clips exist only at
        // the preset speed, so offline we fall back to it.
        private TTSWitVoiceSettings _override;

        // The voice is a preset on the scene's TTS service, chosen in Settings (SetVoice). The
        // clips are baked once per voice in SpeechVoices, so each finds its own baked clips.
        public WitSpeechSynthesizer(TTSSpeaker speaker)
        {
            _speaker = speaker;

            // The Voice SDK's own logs print what is spoken, so they stay hidden in a release
            // build and are shown only in development builds, where they help find speech problems.
            Meta.WitAi.VLog.SuppressLogs = !LogText.Verbose;

            var ev = _speaker.Events;
            ev.OnLoadBegin.AddListener((s, clip) => Debug.Log($"{Tag} Wit load begin: {LogText.Of(clip.textToSpeak)}"));
            ev.OnLoadFailed.AddListener((s, clip, error) =>
            {
                Debug.LogError($"{Tag} Wit load FAILED: {LogText.Of(clip.textToSpeak)} ({error})");
                // Stopping a phrase to say the next one also ends its load; that is not a failure.
                bool stopped = error != null && (error.IndexOf("cancel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 error.IndexOf("abort", StringComparison.OrdinalIgnoreCase) >= 0);
                if (!stopped) WhenLoadFailed?.Invoke(clip.textToSpeak);
            });
            ev.OnLoadSuccess.AddListener((s, clip) => Debug.Log($"{Tag} Wit load ok: {LogText.Of(clip.textToSpeak)}"));
            ev.OnPlaybackStart.AddListener((s, clip) => Debug.Log($"{Tag} Wit playback start: {LogText.Of(clip.textToSpeak)}"));
            ev.OnPlaybackComplete.AddListener((s, clip) => Debug.Log($"{Tag} Wit playback finished: {LogText.Of(clip.textToSpeak)}"));

            var service = _speaker.TTSService;

            // Audio type stays as configured on the TTS service, so runtime clip ids and extensions
            // match the preloaded files in StreamingAssets/TTS.
            Debug.Log($"{Tag} Using Voice SDK TTSSpeaker '{speaker.name}' (voice preset: {speaker.VoiceID}, " +
                      $"service: {(service != null ? service.name : "NONE")}, audio source: {(speaker.AudioSource != null ? speaker.AudioSource.name : "NONE")}).");
        }

        public bool IsReady => _speaker != null && _speaker.TTSService != null;
        public bool IsSpeaking => _speaker != null && _speaker.IsActive;

        /// <summary>Raised with the text when a phrase could not be loaded, so nothing was heard.</summary>
        public event Action<string> WhenLoadFailed;

        /// <summary>
        /// True when a clip for this text is on the device, either baked into the app or kept from
        /// an earlier time it was spoken online. Looks for the actual file: first at the user's
        /// own voice speed (a sentence spoken online at that speed was kept at that speed), then
        /// at the preset's speed, which is the speed of every baked clip.
        /// </summary>
        public bool HasOfflineClip(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || !IsReady) return false;
            // The baked clips are still being copied out of the APK; do not refuse on a guess.
            if (PreloadInstaller.UsesCopiedClips && !PreloadInstaller.Done) return true;
            try
            {
                var service = _speaker.TTSService;
                var preset = string.IsNullOrEmpty(_speaker.VoiceID) ? null : service.GetPresetVoiceSettings(_speaker.VoiceID);
                Meta.WitAi.TTS.Data.TTSVoiceSettings voice = preset != null ? preset : _speaker.customWitVoiceSettings;

                if (HasClipAtOwnSpeed(text)) return true;
                if (ClipExists(service, text, voice, PersistentCache)) return true;
                return !PreloadInstaller.UsesCopiedClips && ClipExists(service, text, voice, PreloadCache);
            }
            catch (Exception e)
            {
                // Unknown is not "missing": let the phrase try to play rather than block it.
                Debug.LogWarning($"{Tag} Could not check for an offline clip: {e.Message}");
                return true;
            }
        }

        /// <summary>
        /// True when the user has chosen a voice speed other than the preset's and a clip of this
        /// text at that speed is on the device. Such clips come only from speaking online, and
        /// are kept in the persistent folder.
        /// </summary>
        private bool HasClipAtOwnSpeed(string text)
        {
            if (_override == null) return false;
            try
            {
                return ClipExists(_speaker.TTSService, text, _override, PersistentCache);
            }
            catch (Exception)
            {
                return false; // unknown: fall back to the preset speed, which is the safe path
            }
        }

        private static bool ClipExists(Meta.WitAi.TTS.TTSService service, string text,
            Meta.WitAi.TTS.Data.TTSVoiceSettings voice, Meta.WitAi.TTS.Data.TTSDiskCacheSettings cache)
        {
            string path = service.GetDiskCachePath(text, null, voice, cache);
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public void Speak(string text, bool interrupt = true, bool userText = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!IsReady)
            {
                Debug.LogError($"{Tag} Wit speaker has no TTSService; cannot speak {LogText.Of(text)}");
                return;
            }

            // Board phrases: play from the baked clips (offline), otherwise stream.
            // User sentences: stream once, then keep the clip in persistent storage for offline replay.
            // On Android the baked clips are copied into the persistent folder at launch (see
            // PreloadInstaller), so everything comes from the Persistent location there.
            var cache = userText || PreloadInstaller.UsesCopiedClips ? PersistentCache : PreloadCache;

            // The baked clips were made at the preset's speed. Offline, a speed override would make
            // their clip ids miss and the phrase would fail silently, so speak at the preset speed,
            // unless this very text was kept at the user's speed, in which case play that.
            bool offline = Application.internetReachability == NetworkReachability.NotReachable;
            bool dropOverride = offline && _override != null && !HasClipAtOwnSpeed(text);
            if (dropOverride) _speaker.ClearVoiceOverride();

            Debug.Log($"{Tag} Wit speak request: {LogText.Of(text)} (interrupt={interrupt}, userText={userText}" +
                      $"{(dropOverride ? ", offline: preset speed" : "")})");
            if (interrupt) _speaker.Speak(text, cache);
            else _speaker.SpeakQueued(text, cache);

            if (dropOverride) _speaker.SetVoiceOverride(_override);
        }

        private static readonly Meta.WitAi.TTS.Data.TTSDiskCacheSettings PreloadCache =
            new Meta.WitAi.TTS.Data.TTSDiskCacheSettings { DiskCacheLocation = Meta.WitAi.TTS.Data.TTSDiskCacheLocation.Preload };

        private static readonly Meta.WitAi.TTS.Data.TTSDiskCacheSettings PersistentCache =
            new Meta.WitAi.TTS.Data.TTSDiskCacheSettings { DiskCacheLocation = Meta.WitAi.TTS.Data.TTSDiskCacheLocation.Persistent };

        public void Stop()
        {
            if (_speaker != null) _speaker.Stop();
        }

        public void SetVoice(SpeechVoice voice)
        {
            if (_speaker == null) return;
            // Preset ids on the TTS service are the Wit voice names in capitals ("WIT$COOPER").
            string id = SpeechVoices.WitName(voice).ToUpperInvariant();
            if (_speaker.VoiceID == id) return;
            if (_speaker.TTSService == null || _speaker.TTSService.GetPresetVoiceSettings(id) == null)
            {
                Debug.LogError($"{Tag} The TTS service has no voice preset '{id}'; keeping '{_speaker.VoiceID}'.");
                return;
            }
            // A speed override is a copy of the old voice: drop it, the caller sets the rate again.
            _speaker.ClearVoiceOverride();
            _override = null;
            _speaker.VoiceID = id;
            Debug.Log($"{Tag} Voice preset: {id}");
        }

        public void SetRate(float rate)
        {
            if (_speaker == null) return;
            int speed = Mathf.RoundToInt(Mathf.Clamp(rate, 0.5f, 2f) * 100f); // Wit speed is a percentage, 50 to 200

            // The preset is the voice the clips were baked with. Any other speed is an override
            // built from a copy of it; back at the preset speed the override is cleared so the
            // clip ids match the baked files again.
            var preset = _speaker.TTSService != null && !string.IsNullOrEmpty(_speaker.VoiceID)
                ? _speaker.TTSService.GetPresetVoiceSettings(_speaker.VoiceID) as TTSWitVoiceSettings
                : null;

            if (preset == null)
            {
                if (_speaker.customWitVoiceSettings != null) _speaker.customWitVoiceSettings.speed = speed;
                return;
            }

            if (speed == preset.speed)
            {
                _speaker.ClearVoiceOverride();
                _override = null;
                return;
            }
            if (_override != null && _override.speed == speed) return;

            _override = new TTSWitVoiceSettings
            {
                SettingsId = preset.SettingsId + "@" + speed,
                PrependedText = preset.PrependedText,
                AppendedText = preset.AppendedText,
                voice = preset.voice,
                style = preset.style,
                pitch = preset.pitch,
                speed = speed,
            };
            _speaker.SetVoiceOverride(_override);
        }

        public void Tick() { }

        public void Dispose() { }
    }
}
