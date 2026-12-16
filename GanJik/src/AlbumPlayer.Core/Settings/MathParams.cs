namespace AlbumPlayer.Core;

/// <summary>
/// Immutable snapshot of all tunable formula constants across the 14 non-brightness-curve math cards
/// (the 9 brightness curve numbers live in <see cref="LightNumbers"/>).
/// Every default matches the original hardcoded code 100%, so default behavior and performance are unchanged.
/// </summary>
public sealed record MathValues {
    // ② Bright & dark areas (Highlights & Shadows)
    public double ShadowsPos { get; init; } = 2.0;      // shadows > 0: shadows / 50.0 = shadows * (2.0 / 100.0)
    public double ShadowsNeg { get; init; } = 1.0;      // shadows < 0: shadows / 100.0 = shadows * (1.0 / 100.0)
    public double HighlightsNeg { get; init; } = 2.0;   // highlights < 0: highlights / 50.0
    public double HighlightsPos { get; init; } = 1.0;   // highlights > 0: highlights / 100.0

    // ③ Vibrance, contrast, saturation & sharpness
    public double VibranceSkin { get; init; } = 0.7;
    public double ContrastCoeff { get; init; } = 0.008;
    public double SaturationCoeff { get; init; } = 0.01;
    public double SharpnessCoeff { get; init; } = 0.02;

    // ④ Graphics card capacity (C) & video load (L)
    public double DrawRoom { get; init; } = 0.75;
    public double DrawLookWork { get; init; } = 1.4;
    public double DrawTurnWork { get; init; } = 4.0;

    // ⑤ Dynamic resolution & AIMD recovery
    public double AimdCut { get; init; } = 0.71;
    public double AimdQuietSecs { get; init; } = 3.0;
    public double AimdRise { get; init; } = 0.05;

    // ⑥ Early-ease M/M/1 & RFC 6298 draw-time jitter
    public double JitterAlpha { get; init; } = 0.125;
    public double JitterBeta { get; init; } = 0.25;
    public double JitterK { get; init; } = 4.0;

    // ⑦ Audio buffer size
    public double SoundJumpMult { get; init; } = 2.0;
    public double SoundMinSecs { get; init; } = 0.2;

    // ⑧ Seek bar & album scroll α-β filter
    public double LeadAlpha { get; init; } = 0.6;
    public int LeadStillMs { get; init; } = 150;

    // ⑨ Free memory trend — Holt's linear smoothing
    public double HoltAlpha { get; init; } = 0.5;
    public double HoltBeta { get; init; } = 0.3;
    public int HoltMaxMb { get; init; } = 2048;

    // ⑩ Drive wait & wake-up learning — RFC 6298
    public double DriveK { get; init; } = 4.0;
    public double DriveWakeMult { get; init; } = 2.0;
    public double DriveWakeDecay { get; init; } = 0.125;

    // ⑪ Drive cooling — Newton's law of cooling
    public int CoolRoomTemp { get; init; } = 25;
    public int CoolEqTemp { get; init; } = 60;
    public double CoolBaseGbMin { get; init; } = 6.0;

    // ⑫ Seek-bar preview memory & proximity/recency eviction
    public int SeekPreviewsKept { get; init; } = 48;
    public double PreviewDistRatio { get; init; } = 0.10;
    public double PreviewRecencyWeight { get; init; } = 0.8;

    // ⑯ Thumbnail cache replacement — GDSF
    public double GdsfAlpha { get; init; } = 1.0;
    public double GdsfBeta { get; init; } = 1.0;

    // ⑰ Adaptive thumbnail RAM cache limit
    public int TileRamMinMb { get; init; } = 64;
    public int TileRamMaxMb { get; init; } = 384;
    public double TileRamPlayYield { get; init; } = 0.5;

    // ⑱ Multi-window GPU weighted fair allocation (water-filling)
    public double GpuFocusWeight { get; init; } = 2.0;
    public double GpuAudioBoost { get; init; } = 1.3;

    // ⑲ Multi-window read-ahead memory water-filling
    public int ReadAheadFreeShare { get; init; } = 8;
    public double ReadAheadFocusBoost { get; init; } = 1.5;

    // ⑳ Drive concurrency learning (throughput slope + Little's law)
    public int DiskConcMaxHdd { get; init; } = 3;
    public int DiskConcMaxSsd { get; init; } = 6;
    public double DiskConcMinGain { get; init; } = 0.08;

    // ㉑ External drive sleep-time learning & next-video preload
    public double SleepPreloadRatio { get; init; } = 0.80;
    public int NextVideoPreloadMb { get; init; } = 16;

    // ㉒ Background encoding PI closed-loop CPU cap
    public int MakeCpuTargetMargin { get; init; } = 10;
    public double MakePiKp { get; init; } = 0.4;
    public double MakePiKi { get; init; } = 0.1;

    // ㉓ Search relevance + exponential half-life recency weight
    public int SearchHalfLifeDays { get; init; } = 30;
    public double SearchRecencyWeight { get; init; } = 0.5;

    // ㉔ Video text/watermark erasing — temporal median background restoration
    public int VideoEraseWindow { get; init; } = 15;
    public int VideoEraseFeather { get; init; } = 6;
    public int QuickCutQuality { get; init; } = 90;
    public int QuickCutReach { get; init; } = 30;

    // ㉕ Sharpest frame finder — Laplacian variance & exposure weighting
    public double SharpSearchRadius { get; init; } = 0.5;
    public int SharpMaxSamples { get; init; } = 15;

    // ㉖ Multi-frame stacking — pyramid shake alignment & ghost-resistant cosine fusion
    public int SharpStackCount { get; init; } = 7;
    public int SharpGhostThreshold { get; init; } = 22;
    public int SharpAlignRadius { get; init; } = 8;

    // ⑬ Similar photos (pHash · 2D DCT · Hamming distance)
    public int SimilarStrict { get; init; } = 2;
    public int SimilarNormal { get; init; } = 4;
    public int SimilarLoose { get; init; } = 6;
    public double SimilarFlatStd { get; init; } = 6.0;

    // ⑭ Face detection (YuNet) & grouping (cosine similarity)
    public double FaceMinScore { get; init; } = 0.8;
    public double FaceOverlap { get; init; } = 0.3;
    public int FaceMinPx { get; init; } = 24;
    public double FaceLikeness { get; init; } = 0.36;

    // ⑮ Auto-thumbnail scene score, scenes and where to cut
    public double AutoWeightFace { get; init; } = 0.55;
    public double AutoWeightSharp { get; init; } = 0.30;
    public double AutoWeightBright { get; init; } = 0.15;
    public double AutoHeadMargin { get; init; } = 0.60;
    public int AutoRangeStart { get; init; } = 10;
    public int AutoRangeEnd { get; init; } = 90;
    public int AutoKeyWidth { get; init; } = 160;
    public int AutoKeyMin { get; init; } = 24;
    public int AutoKeyMax { get; init; } = 300;
    public double AutoSceneCut { get; init; } = 0.35;
    public double AutoSceneAlpha { get; init; } = 0.5;
    public double AutoMmrLambda { get; init; } = 0.5;
    public double AutoBlankEntropy { get; init; } = 2.0;
    public int AutoScenesScored { get; init; } = 6;
    public int AutoFramesPerScene { get; init; } = 2;
    public double AutoLeadBonus { get; init; } = 0.15;
    public double AutoSalFace { get; init; } = 0.5;
    public double AutoSalMotion { get; init; } = 0.3;
    public double AutoSalEdge { get; init; } = 0.2;
    public int AutoMotionGapMs { get; init; } = 200;
}

/// <summary>
/// Lock-free, allocation-free hot-path access to the current formula constants.
/// Updated atomically whenever <see cref="SettingsSnapshot"/> changes.
/// </summary>
public static class MathParams {
    public static readonly MathValues Default = new();
    static volatile MathValues current = Default;

    public static MathValues Current => current;

    public static void Apply(SettingsSnapshot s) {
        current = new MathValues {
            ShadowsPos = s.Get(AppSettings.MathShadowsPos),
            ShadowsNeg = s.Get(AppSettings.MathShadowsNeg),
            HighlightsNeg = s.Get(AppSettings.MathHighlightsNeg),
            HighlightsPos = s.Get(AppSettings.MathHighlightsPos),

            VibranceSkin = s.Get(AppSettings.MathVibranceSkin),
            ContrastCoeff = s.Get(AppSettings.MathContrastCoeff),
            SaturationCoeff = s.Get(AppSettings.MathSaturationCoeff),
            SharpnessCoeff = s.Get(AppSettings.MathSharpnessCoeff),

            DrawRoom = s.Get(AppSettings.MathDrawRoom),
            DrawLookWork = s.Get(AppSettings.MathDrawLookWork),
            DrawTurnWork = s.Get(AppSettings.MathDrawTurnWork),

            AimdCut = s.Get(AppSettings.MathAimdCut),
            AimdQuietSecs = s.Get(AppSettings.MathAimdQuietSecs),
            AimdRise = s.Get(AppSettings.MathAimdRise),

            JitterAlpha = s.Get(AppSettings.MathJitterAlpha),
            JitterBeta = s.Get(AppSettings.MathJitterBeta),
            JitterK = s.Get(AppSettings.MathJitterK),

            SoundJumpMult = s.Get(AppSettings.MathSoundJumpMult),
            SoundMinSecs = s.Get(AppSettings.MathSoundMinSecs),

            LeadAlpha = s.Get(AppSettings.MathLeadAlpha),
            LeadStillMs = s.Get(AppSettings.MathLeadStillMs),

            HoltAlpha = s.Get(AppSettings.MathHoltAlpha),
            HoltBeta = s.Get(AppSettings.MathHoltBeta),
            HoltMaxMb = s.Get(AppSettings.MathHoltMaxMb),

            DriveK = s.Get(AppSettings.MathDriveK),
            DriveWakeMult = s.Get(AppSettings.MathDriveWakeMult),
            DriveWakeDecay = s.Get(AppSettings.MathDriveWakeDecay),

            CoolRoomTemp = s.Get(AppSettings.MathCoolRoomTemp),
            CoolEqTemp = s.Get(AppSettings.MathCoolEqTemp),
            CoolBaseGbMin = s.Get(AppSettings.MathCoolBaseGbMin),

            SeekPreviewsKept = s.Get(AppSettings.MathSeekPreviewsKept),
            PreviewDistRatio = s.Get(AppSettings.MathPreviewDistRatio),
            PreviewRecencyWeight = s.Get(AppSettings.MathPreviewRecencyWeight),

            GdsfAlpha = s.Get(AppSettings.MathGdsfAlpha),
            GdsfBeta = s.Get(AppSettings.MathGdsfBeta),

            TileRamMinMb = s.Get(AppSettings.MathTileRamMinMb),
            TileRamMaxMb = s.Get(AppSettings.MathTileRamMaxMb),
            TileRamPlayYield = s.Get(AppSettings.MathTileRamPlayYield),

            GpuFocusWeight = s.Get(AppSettings.MathGpuFocusWeight),
            GpuAudioBoost = s.Get(AppSettings.MathGpuAudioBoost),

            ReadAheadFreeShare = s.Get(AppSettings.MathReadAheadFreeShare),
            ReadAheadFocusBoost = s.Get(AppSettings.MathReadAheadFocusBoost),

            DiskConcMaxHdd = s.Get(AppSettings.MathDiskConcMaxHdd),
            DiskConcMaxSsd = s.Get(AppSettings.MathDiskConcMaxSsd),
            DiskConcMinGain = s.Get(AppSettings.MathDiskConcMinGain),

            SleepPreloadRatio = s.Get(AppSettings.MathSleepPreloadRatio),
            NextVideoPreloadMb = s.Get(AppSettings.MathNextVideoPreloadMb),

            MakeCpuTargetMargin = s.Get(AppSettings.MathMakeCpuTargetMargin),
            MakePiKp = s.Get(AppSettings.MathMakePiKp),
            MakePiKi = s.Get(AppSettings.MathMakePiKi),

            SearchHalfLifeDays = s.Get(AppSettings.MathSearchHalfLifeDays),
            SearchRecencyWeight = s.Get(AppSettings.MathSearchRecencyWeight),

            VideoEraseWindow = s.Get(AppSettings.MathVideoEraseWindow),
            VideoEraseFeather = s.Get(AppSettings.MathVideoEraseFeather),
            QuickCutQuality = s.Get(AppSettings.MathQuickCutQuality),
            QuickCutReach = s.Get(AppSettings.MathQuickCutReach),

            SharpSearchRadius = s.Get(AppSettings.MathSharpSearchRadius),
            SharpMaxSamples = s.Get(AppSettings.MathSharpMaxSamples),

            SharpStackCount = s.Get(AppSettings.MathSharpStackCount),
            SharpGhostThreshold = s.Get(AppSettings.MathSharpGhostThreshold),
            SharpAlignRadius = s.Get(AppSettings.MathSharpAlignRadius),

            SimilarStrict = s.Get(AppSettings.MathSimilarStrict),
            SimilarNormal = s.Get(AppSettings.MathSimilarNormal),
            SimilarLoose = s.Get(AppSettings.MathSimilarLoose),
            SimilarFlatStd = s.Get(AppSettings.MathSimilarFlatStd),

            FaceMinScore = s.Get(AppSettings.MathFaceMinScore),
            FaceOverlap = s.Get(AppSettings.MathFaceOverlap),
            FaceMinPx = s.Get(AppSettings.MathFaceMinPx),
            FaceLikeness = s.Get(AppSettings.MathFaceLikeness),

            AutoWeightFace = s.Get(AppSettings.MathAutoWeightFace),
            AutoWeightSharp = s.Get(AppSettings.MathAutoWeightSharp),
            AutoWeightBright = s.Get(AppSettings.MathAutoWeightBright),
            AutoHeadMargin = s.Get(AppSettings.MathAutoHeadMargin),
            AutoRangeStart = s.Get(AppSettings.MathAutoRangeStart),
            AutoRangeEnd = s.Get(AppSettings.MathAutoRangeEnd),
            AutoKeyWidth = s.Get(AppSettings.MathAutoKeyWidth),
            AutoKeyMin = s.Get(AppSettings.MathAutoKeyMin),
            AutoKeyMax = s.Get(AppSettings.MathAutoKeyMax),
            AutoSceneCut = s.Get(AppSettings.MathAutoSceneCut),
            AutoSceneAlpha = s.Get(AppSettings.MathAutoSceneAlpha),
            AutoMmrLambda = s.Get(AppSettings.MathAutoMmrLambda),
            AutoBlankEntropy = s.Get(AppSettings.MathAutoBlankEntropy),
            AutoScenesScored = s.Get(AppSettings.MathAutoScenesScored),
            AutoFramesPerScene = s.Get(AppSettings.MathAutoFramesPerScene),
            AutoLeadBonus = s.Get(AppSettings.MathAutoLeadBonus),
            AutoSalFace = s.Get(AppSettings.MathAutoSalFace),
            AutoSalMotion = s.Get(AppSettings.MathAutoSalMotion),
            AutoSalEdge = s.Get(AppSettings.MathAutoSalEdge),
            AutoMotionGapMs = s.Get(AppSettings.MathAutoMotionGapMs),
        };
    }

    public static void SetForChild(MathValues values) => current = values;
}
