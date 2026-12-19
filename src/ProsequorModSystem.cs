using HarmonyLib;
using Newtonsoft.Json;
using Prosequor.Ability;
using Prosequor.Ability.Hooks;
using Prosequor.Client;
using Prosequor.Client.CatEyes;
using Prosequor.Client.Tracker;
using Prosequor.Commands;
using Prosequor.Data;
using Prosequor.Inventory;
using Prosequor.Network;
using Prosequor.Player;
using Prosequor.Progress;
using Prosequor.Xp;
using Prosequor.Xp.Activity;
using Prosequor.Xp.Adapters;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Prosequor;

/// <summary>Entry point: registry, progress behavior, commands, C-menu Skills tab.</summary>
public class ProsequorModSystem : ModSystem
{
    public const string ModId = "prosequor";

    /// <summary>
    /// Per-side instance. Singleplayer runs a client and a server mod system in one process,
    /// so a single static would let one side overwrite the other.
    /// </summary>
    public static ProsequorModSystem? For(ICoreAPI? api) =>
        api?.ModLoader?.GetModSystem<ProsequorModSystem>();

    public SkillRegistry Registry { get; } = new();
    public AttributeStatRegistry AttributeStats { get; } = new();
    public TraitAttributeRegistry TraitAttributes { get; } = new();
    public LevelUpRegistry LevelUps { get; } = new();
    public ProgressionProfile Progression { get; private set; } = ProgressionProfile.Baseline;

    public void SetProgression(ProgressionProfile? profile) =>
        Progression = profile ?? ProgressionProfile.Baseline;
    public PhaseRefreshRegistry PhaseRefresh { get; } = new();
    public AttributeEffectService? AttributeEffects { get; private set; }
    public ProgressEventBus ProgressEvents { get; } = new();
    public XpRuleRegistry XpRules { get; } = new();
    public HookRegistry Hooks { get; } = new();
    public AbilityActionRegistry Actions { get; }
    public CollectionRegistry Collections { get; } = new();
    public CollectibleVariantTable VariantTable { get; } = new();
    public OutputPoolRegistry OutputPools { get; } = new();
    public AffixListRegistry AffixLists { get; } = new();
    public AbilityPipeline? Pipeline { get; private set; }
    public CraftXpAdapter? CraftXp { get; private set; }
    public VoxelWorkXpAdapter? VoxelWorkXp { get; private set; }
    public ActivityWatchService? ActivityWatch { get; private set; }
    public FatherXp? FatherXp { get; private set; }
    public ProgressPark? ProgressPark { get; private set; }
    public ClayFormingRecipeCatalog? ClayFormingRecipes { get; private set; }
    public SmithingRecipeCatalog? SmithingRecipes { get; private set; }
    public KnappingRecipeCatalog? KnappingRecipes { get; private set; }
    public BlockBreakHardnessCatalog? BlockBreakHardness { get; private set; }
    public AnimalWeightCatalog? AnimalWeight { get; private set; }
    public CropLifetimeCatalog? CropLifetime { get; private set; }
    public ProgressNetwork Network { get; } = new();
    public ContentFingerprint? Fingerprint { get; private set; }

    // Patches are process-wide, so client and server share one set and the last side out removes it.
    static readonly object patchLock = new();
    static Harmony? sharedHarmony;
    static int patchUsers;

    ICoreServerAPI? sapi;
    ICoreClientAPI? capi;
    CharacterSkillsTab? skillsTab;
    CharacterStatsPanel? statsPanel;
    CatEyesController? catEyes;
    TrackerOutlineRenderer? trackerOutline;
    LevelUpHudController? levelUpHud;
    HudElementLevelUp? levelUpHudElement;
    SkillWaitingHudController? skillWaitingHud;
    HudElementSkillWaiting? skillWaitingHudElement;
    AnimalAlertOverlayRenderer? animalAlertOverlay;
    Action<LevelUpHudPacket>? levelUpHudHandler;
    Action? levelUpClientReadyHandler;
    Action? levelUpClientLeftHandler;
    Action? skillWaitingDumpHandler;
    Action<ContentFingerprintMismatchPacket>? contentMismatchHandler;
    Action? progressionProfileHandler;
    BlockBreakXpAdapter? blockBreakXpAdapter;
    FishingCatchXpAdapter? fishingCatchXpAdapter;
    CraftXpAdapter? craftXpAdapter;
    VoxelWorkXpAdapter? voxelWorkXpAdapter;
    EventBusListenerDelegate? immConfigListener;
    long activityWatchListenerId;
    long progressFlushListenerId;
    long animalAlertListenerId;
    const int FatherXpCollectDelayMs = 3000;
    readonly Dictionary<string, long> fatherXpCollectCallback = new(StringComparer.Ordinal);
    bool holdsPatches;

    public ProsequorModSystem()
    {
        Actions = new AbilityActionRegistry(Hooks);
        // Effort XP uses Effort.Emit + ActivityWatchService materialization (no shipped wrappers).
    }

    public override bool ShouldLoad(EnumAppSide forSide) => true;

    /// <summary>
    /// Whether a companion mod may run with this Prosequor. Unknown ids are allowed.
    /// Companions call this from their own <c>StartPre</c>; Prosequor's watchdog only logs.
    /// </summary>
    public SupportAnswer QuerySupport(string? modId, string? version) =>
        CompanionSupport.QuerySupport(modId, version);

    public override void StartPre(ICoreAPI api)
    {
        CompanionSupport.WatchdogLog(api);
    }

    public override void Start(ICoreAPI api)
    {
        ProgressEvents.SetLogger(api.Logger);
        if (!AiTaskRegistry.TaskTypes.ContainsKey(AiTaskThreatFlee.TaskCode))
        {
            AiTaskRegistry.Register<AiTaskThreatFlee>(AiTaskThreatFlee.TaskCode);
        }

        api.RegisterEntityBehaviorClass(EntityBehaviorProgress.Code, typeof(EntityBehaviorProgress));
        api.RegisterBlockEntityClass(
            BlockEntityProsequorPedigree.ClassName,
            typeof(BlockEntityProsequorPedigree));
        api.RegisterCollectibleBehaviorClass(
            MetalBitAnvilWorkableBehavior.ClassName,
            typeof(MetalBitAnvilWorkableBehavior));
        ProsequorCarryInventory.RegisterClass(api);

        AbilityBootstrap.RegisterBuiltIns(Hooks, Actions, AffixLists);
        PhaseRefreshRegistry.RegisterBuiltIns(PhaseRefresh);
        AcquirePatches();

        if (api.Side == EnumAppSide.Client)
        {
            LevelUpAudio.ReadGain(api);
        }

        api.Logger.Notification("[{0}] Loaded.", ModId);
    }

    void AcquirePatches()
    {
        lock (patchLock)
        {
            if (holdsPatches)
            {
                return;
            }

            if (sharedHarmony == null)
            {
                sharedHarmony = new Harmony(ModId);
                sharedHarmony.PatchAll(typeof(ProsequorModSystem).Assembly);
                CraftMutateOutputAttributePatches.TryPatchOptionalReaders(sharedHarmony);
                KilnFireXpPatches.TryPatchOptionalIgniters(sharedHarmony);
                CementationAbilityPatches.TryPatchOptionalIgniters(sharedHarmony);
                PlayerModelLibCompat.TryPatch(sharedHarmony);
                KnapsterCompat.TryPatch(sharedHarmony);
                VoxelFinishScope.TryPatchSpawn(sharedHarmony);
                ProsequorStackPedigree.EnsurePedigreeIgnoredForMerge();
            }

            holdsPatches = true;
            patchUsers++;
        }
    }

    void ReleasePatches()
    {
        lock (patchLock)
        {
            if (!holdsPatches)
            {
                return;
            }

            holdsPatches = false;
            patchUsers--;
            if (patchUsers <= 0)
            {
                sharedHarmony?.UnpatchAll(ModId);
                sharedHarmony = null;
                patchUsers = 0;
                BlockInteractSpeedPatch.ResetOverridePatchGate();
            }
        }
    }

    public override void AssetsFinalize(ICoreAPI api)
    {
        // Collection keys (including pools) must exist before skill compile validates <> refs.
        // Affix lists must load before skill compile so add-affix { list, item } can resolve.
        Collections.LoadFromAssets(api);
        OutputPools.LoadFromAssets(api, Collections.Index);
        AffixLists.LoadFromAssets(api);
        AttributeStats.LoadFromAssets(api, Hooks, Actions, Collections.Index);
        Registry.LoadFromAssets(api, Hooks, Actions, Collections.Index, AttributeStats);
        TraitAttributes.LoadFromAssets(api, AttributeStats);
        TraitAttributes.LoadClassProfiles(api, AttributeStats, Registry);
        LevelUps.LoadFromAssets(api, AttributeStats);
        AttributeEffects = new AttributeEffectService(AttributeStats.EffectIndex, PhaseRefresh);
        Pipeline = new AbilityPipeline(Actions, Registry, AttributeStats);
        XpRules.LoadFromSkills(api, Registry);
        // Character classes may have loaded before stats: an empty catalog used to clear the
        // score cache and abort mutate. Re-mutate only when that cache is still empty so we
        // never rebuild scores from already-stripped leftover traits.
        if (TraitAttributes.ClassStartingScores.Count == 0)
        {
            CharacterTraitAttributePatches.MutateAndRebuildSkillSets(api, this);
        }
        else
        {
            TraitAttributes.RebuildClassSkillSets(Registry, api);
        }

        Fingerprint = ContentFingerprint.Compute(
            Registry,
            AttributeStats,
            Collections.Index,
            OutputPools,
            AffixLists,
            TraitAttributes,
            LevelUps);
        Network.SetFingerprint(Fingerprint);

        ProgressionProfile baseline = ProgressionLoader.LoadBaseline(api);
        if (api.Side == EnumAppSide.Server)
        {
            Dictionary<string, ProgressionProfile> presets = ProgressionLoader.LoadPresets(api, baseline);
            Progression = ProgressionLoader.ApplyServerSelection(api, baseline, presets);
            if (ProgressPark != null)
            {
                ProgressPark.MaxPlayerLevel = Progression.MaxPlayerLevel;
            }
        }
        else
        {
            Progression = baseline;
        }
        api.Logger.Notification(
            "[{0}] Content fingerprint v{1} {2}",
            ModId,
            Fingerprint.Version,
            Fingerprint.Hash);

        if (api is ICoreClientAPI clientApi)
        {
            ProsequorCarryInventory.RegisterSlotBackgroundIcon(clientApi);
        }

        MetalBitAnvilWorkableBehavior.AttachAll(api);

        lock (patchLock)
        {
            if (sharedHarmony != null)
            {
                BlockInteractSpeedPatch.PatchDeclaredOverrides(sharedHarmony);
            }
        }
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        Network.StartServer(api);
        blockBreakXpAdapter = new BlockBreakXpAdapter(api);
        fishingCatchXpAdapter = new FishingCatchXpAdapter(api);
        craftXpAdapter = new CraftXpAdapter(api);
        CraftXp = craftXpAdapter;
        voxelWorkXpAdapter = new VoxelWorkXpAdapter(api);
        VoxelWorkXp = voxelWorkXpAdapter;

        Effort.RegisterPoll(Effort.PollIdMount, EffortMountEmitter.TryPoll);
        Effort.RegisterPoll(Effort.PollIdFishing, EffortFishingEmitter.TryPoll);
        Effort.RegisterPoll(Effort.PollIdFoot, EffortFootEmitter.TryPoll);
        Effort.RegisterPoll(Effort.PollIdTemporalDrain, EffortTemporalDrainEmitter.TryPoll);
        Effort.RegisterPoll(Effort.PollIdAcclimating, EffortAcclimationEmitter.TryPoll);

        // World items/blocks exist by GameReady; expand collection membership then.
        api.Event.ServerRunPhase(EnumServerRunPhase.GameReady, () =>
        {
            Collections.RebuildMembership(api);
            OutputPools.ApplyToIndex(api, Collections.Index);

            VariantTable.Clear();
            DecorativePotteryVariants.Populate(api, VariantTable);

            ClayFormingRecipes = ClayFormingRecipeCatalog.Build(api);
            ClayFormingRecipes.FillClayFormedCollection(Collections.Index);
            api.Logger.Notification(
                "[prosequor] Clayforming recipe catalog: {0} recipes, voxels/unit {1}–{2}, clay-formed codes {3}.",
                ClayFormingRecipes.RecipeCount,
                ClayFormingRecipes.MinVoxelsPerUnit,
                ClayFormingRecipes.MaxVoxelsPerUnit,
                ClayFormingRecipes.OutputCodes.Count);

            SmithingRecipes = SmithingRecipeCatalog.Build(api);
            SmithingRecipes.FillSmithingFormedCollection(Collections.Index);
            Collections.Index.ApplyExcludes(msg => api.Logger.Warning(msg));
            Collections.Index.MaterializeUnions(msg => api.Logger.Warning(msg));
            api.Logger.Notification(
                "[prosequor] Smithing recipe catalog: {0} recipes, voxels/unit {1}–{2}, smithing-formed codes {3}.",
                SmithingRecipes.RecipeCount,
                SmithingRecipes.MinVoxelsPerUnit,
                SmithingRecipes.MaxVoxelsPerUnit,
                SmithingRecipes.OutputCodes.Count);

            KnappingRecipes = KnappingRecipeCatalog.Build(api);
            api.Logger.Notification(
                "[prosequor] Knapping recipe catalog: {0} recipes, voxels/unit {1}–{2}.",
                KnappingRecipes.RecipeCount,
                KnappingRecipes.MinVoxelsPerUnit,
                KnappingRecipes.MaxVoxelsPerUnit);

            // Bake after all membership sources (patterns, pools, clay-formed, smithing-formed) are filled.
            TagCriterion.BindAll(Registry, AttributeStats, Collections.Index);

            BlockBreakHardness = BlockBreakHardnessCatalog.Build(api);
            LogHardnessDomain(api, BlockBreakHardnessCatalog.DomainDig);
            LogHardnessDomain(api, BlockBreakHardnessCatalog.DomainMine);
            LogHardnessDomain(api, BlockBreakHardnessCatalog.DomainChop);

            AnimalWeight = AnimalWeightCatalog.Build(api, Collections.Index);
            if (AnimalWeight.TryGet() is AnimalWeightCatalog.Range animalSpan)
            {
                AnimalWeightCatalog.Range? trapSpan = AnimalWeight.TryGetTrappable();
                api.Logger.Notification(
                    "[prosequor] Animal weight catalog: {0} food animals, weight {1:0.###}–{2:0.###}; {3} trappable, weight {4:0.###}–{5:0.###}.",
                    animalSpan.EntityCount,
                    animalSpan.Min,
                    animalSpan.Max,
                    trapSpan?.EntityCount ?? 0,
                    trapSpan?.Min ?? 0f,
                    trapSpan?.Max ?? 0f);
            }

            CropLifetime = CropLifetimeCatalog.Build(api);
            if (CropLifetime.TryGet() is CropLifetimeCatalog.Range cropSpan)
            {
                api.Logger.Notification(
                    "[prosequor] Crop lifetime catalog: {0} blocks, growth days {1:0.###}–{2:0.###}.",
                    cropSpan.BlockCount,
                    cropSpan.Min,
                    cropSpan.Max);
            }
            else
            {
                api.Logger.Notification("[prosequor] Crop lifetime catalog: none.");
            }
        });

        void LogHardnessDomain(ICoreAPI api, string domain)
        {
            BlockBreakHardnessCatalog.DomainRange? range = BlockBreakHardness?.TryGet(domain);
            if (range == null)
            {
                api.Logger.Notification("[prosequor] Block-break hardness ({0}): none.", domain);
                return;
            }

            api.Logger.Notification(
                "[prosequor] Block-break hardness ({0}): {1} blocks, Resistance {2:0.###}–{3:0.###}.",
                domain,
                range.Value.BlockCount,
                range.Value.Min,
                range.Value.Max);
        }

        ProgressCommands.Register(api);
        ClayFormCraftAttribution.RegisterServer(api);
        CraftMutateOutputStation.RegisterServer(api);
        FatherXp = new FatherXp(api, Registry);
        FatherXp.Load();
        ProgressPark = new ProgressPark { MaxPlayerLevel = Progression.MaxPlayerLevel };
        TryPreloadProgressPark();
        api.Event.SaveGameLoaded += OnSaveGameLoaded;
        api.Event.GameWorldSave += OnFatherXpWorldSave;
        api.Event.PlayerJoin += OnPlayerJoin;
        api.Event.PlayerNowPlaying += OnPlayerNowPlaying;
        api.Event.PlayerDisconnect += OnPlayerDisconnect;
        immConfigListener = OnImmServerConfig;
        api.Event.RegisterEventBusListener(immConfigListener, 0.5, "imm." + ModId);
        ActivityWatch = new ActivityWatchService(api, XpRules);
        // Host (and anyone already spawned) inited before this listener existed.
        foreach (IServerPlayer player in api.World.AllOnlinePlayers.OfType<IServerPlayer>())
        {
            if (TryGetLiveProgress(player) is EntityBehaviorProgress progress)
            {
                AdmitInitialized(player, progress);
            }

            PushProgression(player);
            if (player.ConnectionState is EnumClientState.Connected or EnumClientState.Playing)
            {
                ScheduleFatherXpCollect(player);
            }
        }

        activityWatchListenerId = api.Event.RegisterGameTickListener(
            OnActivityWatchTick,
            PlayerWorkBuckets.TickMs);
        progressFlushListenerId = api.Event.RegisterGameTickListener(
            OnProgressFlushTick,
            150);
        animalAlertListenerId = api.Event.RegisterGameTickListener(
            _ => AnimalAlertService.Tick(AnimalAlertService.TickMs / 1000f),
            AnimalAlertService.TickMs);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        PlayerInteractionStation.ClientAfterBasicSlotsResized =
            CarryInventoryDialogPatch.RequestRecomposeIfOpen;
        Network.StartClient(api);
        catEyes = new CatEyesController(api);
        trackerOutline = new TrackerOutlineRenderer(api);
        animalAlertOverlay = new AnimalAlertOverlayRenderer(api, trackerOutline);
        levelUpHud = new LevelUpHudController(api);
        levelUpHudElement = new HudElementLevelUp(api, levelUpHud);
        levelUpHudHandler = packet => levelUpHud?.Enqueue(packet);
        Network.LevelUpHudReceived += levelUpHudHandler;
        // Join catch-up can deliver level-ups while the connecting screen is still
        // dispatching packets. Soundconfig exists only after level finalize, and
        // the banner itself waits until the in-game HUD is drawing.
        levelUpClientReadyHandler = () => levelUpHud?.OnClientReady();
        levelUpClientLeftHandler = () => levelUpHud?.OnClientLeft();
        api.Event.LevelFinalize += levelUpClientReadyHandler;
        api.Event.LeaveWorld += levelUpClientLeftHandler;
        api.Event.LeftWorld += levelUpClientLeftHandler;
        skillsTab = new CharacterSkillsTab(api, Network);
        skillWaitingHud = new SkillWaitingHudController(
            api,
            Network,
            skillId => skillsTab?.TrySelectTab(skillId) == true,
            () => skillWaitingHudElement?.IsOpened() == true);
        skillWaitingHudElement = new HudElementSkillWaiting(api, skillWaitingHud);
        statsPanel = new CharacterStatsPanel(api);

        ItemTooltipStatsBand.Register(ArmorTooltipStatsBand.TryProvide);
        ItemTooltipStatsBand.Register(ClothingTooltipStatsBand.TryProvide);
        ItemTooltipStatsBand.Register(WeaponToolTooltipStatsBand.TryProvide);

        // Tick observe must not wait on BlockTexturesLoaded — that event is easy to miss
        // timing-wise and is unrelated to unlock-point mirroring.
        skillWaitingHud.Start();

        skillWaitingDumpHandler = () =>
        {
            string dump = skillWaitingHud?.FormatStatusDump() ?? "skill-waiting controller missing";
            api.Logger.Notification("[prosequor] skillhint {0}", dump);
            api.ShowChatMessage("[prosequor] skillhint " + dump);
        };
        Network.SkillWaitingDumpRequested += skillWaitingDumpHandler;

        contentMismatchHandler = OnContentMismatch;
        Network.ContentMismatchReceived += contentMismatchHandler;
        progressionProfileHandler = () => skillsTab?.RefreshAfterProgressionSync();
        Network.ProgressionProfileReceived += progressionProfileHandler;

#if DEBUG
        api.ChatCommands
            .GetOrCreate("prosequor")
            .WithDescription("Prosequor client tools")
            .BeginSubCommand("fingerprint")
                .WithDescription("Show the local compiled-content fingerprint")
                .HandleWith(_ =>
                {
                    if (Fingerprint == null)
                    {
                        return TextCommandResult.Error("Content fingerprint is not ready.");
                    }

                    return TextCommandResult.Success(
                        $"v{Fingerprint.Version} {Fingerprint.Hash}");
                })
            .EndSubCommand();
#endif

        // Character dialog exists after BlockTexturesLoaded / gui load.
        // Stats compose is a Harmony postfix on Essentials ComposeStatsGui.
        api.Event.BlockTexturesLoaded += () =>
        {
            skillsTab?.Start();
            skillWaitingHud?.AttachCharacterDialog(
                api.Gui.LoadedGuis.Find(g => g is GuiDialogCharacterBase) as GuiDialogCharacterBase);
            statsPanel?.Start();
        };
    }

    public override void Dispose()
    {
        if (sapi != null)
        {
            sapi.Event.SaveGameLoaded -= OnSaveGameLoaded;
            sapi.Event.GameWorldSave -= OnFatherXpWorldSave;
            CancelFatherXpCollect();
            FatherXp?.Save();
            FatherXp = null;
            ProgressPark?.Clear();
            ProgressPark = null;
            sapi.Event.PlayerJoin -= OnPlayerJoin;
            sapi.Event.PlayerNowPlaying -= OnPlayerNowPlaying;
            sapi.Event.PlayerDisconnect -= OnPlayerDisconnect;
            if (immConfigListener != null)
            {
                sapi.Event.UnregisterEventBusListener(immConfigListener);
                immConfigListener = null;
            }
            if (activityWatchListenerId != 0)
            {
                sapi.Event.UnregisterGameTickListener(activityWatchListenerId);
                activityWatchListenerId = 0;
            }

            if (progressFlushListenerId != 0)
            {
                sapi.Event.UnregisterGameTickListener(progressFlushListenerId);
                progressFlushListenerId = 0;
            }

            if (animalAlertListenerId != 0)
            {
                sapi.Event.UnregisterGameTickListener(animalAlertListenerId);
                animalAlertListenerId = 0;
            }

            Effort.UnregisterPoll(Effort.PollIdMount);
            Effort.UnregisterPoll(Effort.PollIdFishing);
            Effort.UnregisterPoll(Effort.PollIdFoot);
            Effort.UnregisterPoll(Effort.PollIdTemporalDrain);
            Effort.UnregisterPoll(Effort.PollIdAcclimating);
        }

        blockBreakXpAdapter = null;
        fishingCatchXpAdapter = null;
        craftXpAdapter = null;
        CraftXp = null;
        voxelWorkXpAdapter = null;
        VoxelWorkXp = null;
        ActivityWatch = null;
        Pipeline = null;

        catEyes?.Dispose();
        catEyes = null;
        trackerOutline?.Dispose();
        trackerOutline = null;
        skillsTab?.Dispose();
        skillsTab = null;
        statsPanel?.Dispose();
        statsPanel = null;
        if (levelUpHudHandler != null)
        {
            Network.LevelUpHudReceived -= levelUpHudHandler;
            levelUpHudHandler = null;
        }

        if (capi != null && levelUpClientReadyHandler != null)
        {
            capi.Event.LevelFinalize -= levelUpClientReadyHandler;
            levelUpClientReadyHandler = null;
        }

        if (capi != null && levelUpClientLeftHandler != null)
        {
            capi.Event.LeaveWorld -= levelUpClientLeftHandler;
            capi.Event.LeftWorld -= levelUpClientLeftHandler;
            levelUpClientLeftHandler = null;
        }

        if (skillWaitingDumpHandler != null)
        {
            Network.SkillWaitingDumpRequested -= skillWaitingDumpHandler;
            skillWaitingDumpHandler = null;
        }

        if (contentMismatchHandler != null)
        {
            Network.ContentMismatchReceived -= contentMismatchHandler;
            contentMismatchHandler = null;
        }

        if (progressionProfileHandler != null)
        {
            Network.ProgressionProfileReceived -= progressionProfileHandler;
            progressionProfileHandler = null;
        }

        Network.Stop();

        if (levelUpHudElement != null)
        {
            levelUpHudElement.TryClose();
            levelUpHudElement.Dispose();
            levelUpHudElement = null;
        }

        levelUpHud = null;
        if (skillWaitingHudElement != null)
        {
            skillWaitingHudElement.TryClose();
            skillWaitingHudElement.Dispose();
            skillWaitingHudElement = null;
        }

        skillWaitingHud = null;
        animalAlertOverlay?.Dispose();
        animalAlertOverlay = null;

        ItemTooltipStatsBand.ClearProviders();
        ItemstackInfoTooltipPatches.DisposeIcons();

        PlayerInteractionStation.ClientAfterBasicSlotsResized = null;
        capi = null;
        sapi = null;

        Ability.ProsequorChunkPedigree.FlushAllDirty();
        ReleasePatches();
    }

    void OnContentMismatch(ContentFingerprintMismatchPacket packet)
    {
        if (capi == null)
        {
            return;
        }

        capi.Logger.Warning(
            "[{0}] Content fingerprint mismatch: client v{1} {2} server v{3} {4}",
            ModId,
            packet.ClientSchema,
            packet.ClientHash,
            packet.ServerSchema,
            packet.ServerHash);

        string message = Lang.Get(
            "prosequor:content-mismatch",
            ContentFingerprint.Abbreviate(packet.ClientHash),
            ContentFingerprint.Abbreviate(packet.ServerHash));
        capi.ShowChatMessage(message);
        capi.TriggerIngameError(this, "prosequor-content", message);
    }

    void OnSaveGameLoaded()
    {
        FatherXp?.Load();
        TryPreloadProgressPark();
    }

    void TryPreloadProgressPark()
    {
        if (sapi == null || ProgressPark == null)
        {
            return;
        }

        int loaded = ProgressPark.Preload(
            sapi,
            Registry,
            Pipeline?.RuleIndex,
            TraitAttributes.BaseSkillSet,
            AttributeStats,
            TraitAttributes);
        if (loaded > 0)
        {
            sapi.Logger.Notification("[{0}] Parked progress for {1} player(s).", ModId, loaded);
        }
    }

    void OnFatherXpWorldSave()
    {
        // Before LoadAndSaveGame copies chunk moddata (we register earlier than that system).
        Ability.ProsequorChunkPedigree.FlushAllDirty();
        FatherXp?.Save();
    }

    void OnPlayerJoin(IServerPlayer byPlayer)
    {
        ProgressPark?.Evict(byPlayer.PlayerUID);
        // Reconnect can reuse an entity that already ran AfterInitialized (and was forgotten on leave).
        // Offline XP waits until NowPlaying — the client is still loading here.
        if (TryGetLiveProgress(byPlayer) is EntityBehaviorProgress progress)
        {
            AdmitInitialized(byPlayer, progress);
        }
    }

    void OnPlayerNowPlaying(IServerPlayer byPlayer)
    {
        if (TryGetLiveProgress(byPlayer) is EntityBehaviorProgress progress)
        {
            AdmitInitialized(byPlayer, progress);
        }

        PushProgression(byPlayer);
        ScheduleFatherXpCollect(byPlayer);
    }

    /// <summary>
    /// NowPlaying means the client has finished loading. Wait a few seconds, then
    /// drain offline XP so the level-up lands after the player is actually in.
    /// </summary>
    void ScheduleFatherXpCollect(IServerPlayer player)
    {
        if (sapi == null || string.IsNullOrEmpty(player.PlayerUID))
        {
            return;
        }

        string uid = player.PlayerUID;
        CancelFatherXpCollect(uid);
        long id = sapi.Event.RegisterCallback(
            _ =>
            {
                fatherXpCollectCallback.Remove(uid);
                if (sapi.World.PlayerByUid(uid) is IServerPlayer still)
                {
                    FatherXp?.Collect(still);
                }
            },
            FatherXpCollectDelayMs,
            permittedWhilePaused: true);
        fatherXpCollectCallback[uid] = id;
    }

    void CancelFatherXpCollect(string playerUid)
    {
        if (sapi == null || !fatherXpCollectCallback.Remove(playerUid, out long id))
        {
            return;
        }

        sapi.Event.UnregisterCallback(id);
    }

    void CancelFatherXpCollect()
    {
        if (sapi == null)
        {
            fatherXpCollectCallback.Clear();
            return;
        }

        foreach (long id in fatherXpCollectCallback.Values)
        {
            sapi.Event.UnregisterCallback(id);
        }

        fatherXpCollectCallback.Clear();
    }

    void OnImmServerConfig(string eventName, ref EnumHandling handling, IAttribute data)
    {
        if (sapi == null)
        {
            return;
        }

        ProgressionProfile baseline = ProgressionLoader.LoadBaseline(sapi);
        Dictionary<string, ProgressionProfile> presets = ProgressionLoader.LoadPresets(sapi, baseline);
        Progression = ProgressionLoader.ApplyServerSelection(sapi, baseline, presets);
        if (ProgressPark != null)
        {
            ProgressPark.MaxPlayerLevel = Progression.MaxPlayerLevel;
        }

        if (sapi.World?.AllOnlinePlayers == null)
        {
            return;
        }

        foreach (IServerPlayer player in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
        {
            PushProgression(player);
        }
    }

    void PushProgression(IServerPlayer player)
    {
        Network.SendProgressionProfile(player, Progression);
    }

    void OnPlayerDisconnect(IServerPlayer byPlayer)
    {
        CancelFatherXpCollect(byPlayer.PlayerUID);
        ActivityWatch?.ForgetPlayer(byPlayer.PlayerUID);
        EntityBehaviorProgress? progress = TryGetLiveProgress(byPlayer);
        progress?.FlushSave();
        ProgressPark?.ParkLive(
            byPlayer.PlayerUID,
            progress,
            Pipeline?.RuleIndex,
            Registry,
            TraitAttributes);
    }

    /// <summary>
    /// Enroll a player whose progress behavior has finished init. Idempotent.
    /// </summary>
    public void AdmitInitialized(IServerPlayer player, EntityBehaviorProgress progress)
    {
        progress.EnsureLoaded(player, Registry);
        ActivityWatch?.RememberPlayer(player.PlayerUID);
        TryApplyClassProfile(player);
    }

    void TryApplyClassProfile(IServerPlayer player)
    {
        if (sapi == null)
        {
            return;
        }

        CharacterSystem? characters = sapi.ModLoader.GetModSystem<CharacterSystem>();
        if (characters == null)
        {
            return;
        }

        TraitAttributeConverter.TryApplyOnSelection(player, characters, TraitAttributes, Registry);
    }

    void OnActivityWatchTick(float dt)
    {
        if (ActivityWatch == null)
        {
            return;
        }

        IReadOnlyList<IServerPlayer> slice = ActivityWatch.ResolveCurrent();
        int generation = ActivityWatch.CurrentGeneration;
        ActivityWatch.Tick(slice);
        RidingPlayerStats.Tick(slice);
        ActivityWatch.TickMaintenance(slice, generation);
        ActivityWatch.Advance();
    }

    void OnProgressFlushTick(float dt)
    {
        if (sapi == null)
        {
            return;
        }

        foreach (IPlayer player in sapi.World.AllOnlinePlayers)
        {
            if (TryGetLiveProgress(player) is EntityBehaviorProgress progress)
            {
                progress.FlushPendingCoalesced();
            }
        }
    }

    /// <summary>
    /// Register a watcher poll for continuous <c>prosequor:effort</c> when there is no natural
    /// emit site. Return null when inactive; otherwise tokens + roles. Same id last-wins.
    /// Prefer <see cref="EmitEffort"/> when the game already pulses.
    /// </summary>
    public void RegisterEffortPoll(string id, EffortPoll poll) =>
        Effort.RegisterPoll(id, poll);

    /// <summary>Remove a previously registered effort poll.</summary>
    public void UnregisterEffortPoll(string id) =>
        Effort.UnregisterPoll(id);

    /// <summary>
    /// Push an effort stamp for rate XP (<c>prosequor:effort</c>). Prefer <see cref="EffortToken"/>
    /// for standard tags; supply target/mount/ground the emitter already knows.
    /// </summary>
    public void EmitEffort(
        IPlayer player,
        EffortToken token,
        string? target = null,
        string? mount = null,
        string? ground = null,
        string? channel = null) =>
        Effort.Emit(player, token, target, mount, ground, channel);

    /// <inheritdoc cref="EmitEffort(IPlayer, EffortToken, string?, string?, string?, string?)"/>
    public void EmitEffort(
        IPlayer player,
        IReadOnlyList<EffortToken> tokens,
        string? target = null,
        string? mount = null,
        string? ground = null,
        string? channel = null) =>
        Effort.Emit(player, tokens, target, mount, ground, channel);

    /// <inheritdoc cref="EmitEffort(IPlayer, EffortToken, string?, string?, string?, string?)"/>
    public void EmitEffort(
        IPlayer player,
        IReadOnlyList<string> tokens,
        string? target = null,
        string? mount = null,
        string? ground = null,
        string? channel = null) =>
        Effort.Emit(player, tokens, target, mount, ground, channel);

    /// <summary>
    /// Award discrete amount XP (<c>prosequor:deed</c>) for a payee. Resolves at the call and
    /// pays through FatherXp (online or mailbox). Prefer <see cref="DeedToken"/> for standard tags.
    /// Quantity and ingredients are summed from the unit lists. Measures are read from
    /// <paramref name="target"/> / <paramref name="subject"/>.
    /// </summary>
    public void EmitDeed(
        string playerUid,
        DeedToken token,
        string? caller = null,
        string? target = null,
        string? mount = null,
        string? ground = null,
        string? lastCraft = null,
        BlockPos? position = null,
        IReadOnlyList<Deed.QuantityUnit>? outputs = null,
        IReadOnlyList<Deed.QuantityUnit>? inputs = null,
        ItemStack? subject = null) =>
        Deed.Emit(
            sapi!,
            playerUid,
            token,
            caller,
            target,
            mount,
            ground,
            lastCraft,
            position,
            outputs,
            inputs,
            subject: subject);

    /// <inheritdoc cref="EmitDeed(string, DeedToken, string?, string?, string?, string?, string?, BlockPos?, IReadOnlyList{Deed.QuantityUnit}?, IReadOnlyList{Deed.QuantityUnit}?, ItemStack?)"/>
    public void EmitDeed(
        string playerUid,
        IReadOnlyList<string> tokens,
        string? caller = null,
        string? target = null,
        string? mount = null,
        string? ground = null,
        string? lastCraft = null,
        BlockPos? position = null,
        IReadOnlyList<Deed.QuantityUnit>? outputs = null,
        IReadOnlyList<Deed.QuantityUnit>? inputs = null,
        ItemStack? subject = null) =>
        Deed.Emit(
            sapi!,
            playerUid,
            tokens,
            caller,
            target,
            mount,
            ground,
            lastCraft,
            position,
            outputs,
            inputs,
            subject: subject);

    /// <inheritdoc cref="EmitDeed(string, DeedToken, string?, string?, string?, string?, string?, BlockPos?, IReadOnlyList{Deed.QuantityUnit}?, IReadOnlyList{Deed.QuantityUnit}?, ItemStack?)"/>
    public void EmitDeed(
        IPlayer player,
        IReadOnlyList<string> tokens,
        string? caller = null,
        string? target = null,
        string? mount = null,
        string? ground = null,
        string? lastCraft = null,
        BlockPos? position = null,
        IReadOnlyList<Deed.QuantityUnit>? outputs = null,
        IReadOnlyList<Deed.QuantityUnit>? inputs = null,
        ItemStack? subject = null) =>
        Deed.Emit(
            sapi!,
            player,
            tokens,
            caller,
            target,
            mount,
            ground,
            lastCraft,
            position,
            outputs,
            inputs,
            subject: subject);

    internal void PublishLevelUp(LevelUpEvent evt)
    {
        ProgressEvents.Publish(evt);
        if (evt.SuppressDefaultNotification)
        {
            return;
        }

        string message;
        if (evt.Track == ProgressTrack.Player)
        {
            message = Lang.GetL(
                evt.Player.LanguageCode,
                "prosequor:levelup-player",
                evt.NewLevel);
        }
        else
        {
            string skillName = evt.SkillId != null && Registry.TryGet(evt.SkillId, out SkillDef def)
                ? SkillRegistry.DisplayName(def, evt.Player.LanguageCode)
                : evt.SkillId ?? "";
            message = Lang.GetL(
                evt.Player.LanguageCode,
                "prosequor:levelup-skill",
                skillName,
                evt.NewLevel);
        }

        string data = JsonConvert.SerializeObject(new
        {
            type = "prosequor:level-up",
            version = 1,
            track = evt.Track == ProgressTrack.Player ? "player" : "skill",
            skill = evt.SkillId,
            previousLevel = evt.PreviousLevel,
            newLevel = evt.NewLevel
        });

        evt.Player.SendMessage(
            GlobalConstants.InfoLogChatGroup,
            message,
            EnumChatType.Notification,
            data);
    }

    public static IPlayerProgress? GetProgress(IPlayer player) =>
        TryGetLiveProgress(player);

    /// <summary>
    /// Entity.GetBehavior NREs when SidedProperties is null (Properties / Server unset).
    /// Online players can be in that state during spawn or skipped character selection.
    /// </summary>
    public static EntityBehaviorProgress? TryGetLiveProgress(IPlayer? player)
    {
        Entity? entity = player?.Entity;
        if (entity?.SidedProperties?.Behaviors == null)
        {
            return null;
        }

        return entity.GetBehavior<EntityBehaviorProgress>();
    }

    /// <summary>
    /// Online: the entity behavior. Offline: the parked snapshot, if this uptime loaded it.
    /// </summary>
    public static IPlayerProgress? GetProgress(ICoreAPI? api, string? playerUid)
    {
        if (api == null || string.IsNullOrWhiteSpace(playerUid))
        {
            return null;
        }

        ProsequorModSystem? mod = For(api);
        if (mod == null)
        {
            return null;
        }

        if (mod.sapi?.World.PlayerByUid(playerUid) is IPlayer player)
        {
            IPlayerProgress? live = TryGetLiveProgress(player);
            if (live != null)
            {
                return live;
            }
        }

        return mod.ProgressPark?.TryGet(playerUid);
    }

    /// <summary>Called from Harmony OnBlockBroken postfix (server only).</summary>
    internal void NotifyBlockBrokenXp(IPlayer byPlayer, Block broken, BlockPos pos) =>
        blockBreakXpAdapter?.NotifyBlockBroken(byPlayer, broken, pos);

    /// <summary>Called from Harmony OnBlockExploded postfix (server only).</summary>
    internal void NotifyBlockExplodedXp(
        string? playerUid,
        Block broken,
        BlockPos pos,
        string? bombCaller) =>
        blockBreakXpAdapter?.NotifyBlockExploded(playerUid, broken, pos, bombCaller);

    /// <summary>Called from fishing catch-scope EntityPlayer.TryGiveItemStack prefix (server only).</summary>
    internal void NotifyFishCatchDrops(IPlayer byPlayer, ItemStack caught) =>
        FishingCatchDrops.ApplyPrefix(sapi!.World, byPlayer, caught);

    /// <summary>Called from fishing catch-scope EntityPlayer.TryGiveItemStack postfix (server only).</summary>
    internal void NotifyFishCatchXp(IPlayer byPlayer, ItemStack caught) =>
        fishingCatchXpAdapter?.NotifyCatch(byPlayer, caught);
}
