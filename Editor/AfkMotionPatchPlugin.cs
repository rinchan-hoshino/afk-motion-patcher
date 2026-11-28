#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.fluent;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

[assembly: ExportsPlugin(typeof(THE_cattail.AfkMotionPatcher.AfkMotionPatchPlugin))]

namespace THE_cattail.AfkMotionPatcher
{
    internal sealed class AfkMotionPatchPlugin : Plugin<AfkMotionPatchPlugin>
    {
        public override string QualifiedName => "com.the-cattail.afk-motion-patcher";
        public override string DisplayName => "AFK Motion Patcher";

        protected override void Configure()
        {
            InPhase(BuildPhase.Optimizing)
                .WithRequiredExtension(typeof(AnimatorServicesContext), sequence =>
                {
                    sequence.Run(AfkMotionPatchPass.Instance);
                    sequence.Run(AfkMotionPatchCleanupPass.Instance);
                });
        }
    }

    [RunsOnPlatforms(WellKnownPlatforms.VRChatAvatar30)]
    [DependsOnContext(typeof(AnimatorServicesContext))]
    internal sealed class AfkMotionPatchPass : Pass<AfkMotionPatchPass>
    {
        protected override void Execute(nadena.dev.ndmf.BuildContext context)
        {
            var avatarRoot = context.AvatarRootObject;
            if (avatarRoot == null) return;

            var activePatches = avatarRoot.GetComponentsInChildren<AfkMotionPatch>(true)
                .Where(p => p != null && p.enabled && p.gameObject.activeInHierarchy)
                .OrderBy(p => AnimationUtility.CalculateTransformPath(p.transform, avatarRoot.transform), StringComparer.Ordinal)
                .ToArray();
            if (activePatches.Length == 0) return;

            if (activePatches.Length > 1)
            {
                ReportSourceError(activePatches[0], $"[AfkMotionPatch] Multiple active AFK Motion Patch components were found under avatar={avatarRoot.name}. Keep exactly one enabled component.");
                return;
            }

            var patch = activePatches[0];
            var controllerContext = context.Extension<AnimatorServicesContext>().ControllerContext;
            if (!controllerContext.Controllers.TryGetValue(
                    VRCAvatarDescriptor.AnimLayerType.Action, out var actionSlot) || actionSlot == null)
            {
                ReportSourceError(patch, $"[AfkMotionPatch] VRChat Action layer slot is unavailable for avatar={avatarRoot.name}.");
                return;
            }

            if (!ApplySinglePatch(avatarRoot, patch, controllerContext, actionSlot,
                    out var lockedActionEyeStates, out var strippedExistingAfkTransitions,
                    out var selectedStateCount, out var appendedLayerCount, out var retargetedClipCount,
                    out var copiedSourceCurves, out var appendedMappedCurves,
                    out var enabledPhysBoneCount, out var resetBlendShapeCurveCount,
                    out var sourceControllerName))
            {
                return;
            }

            Debug.Log($"[AfkMotionPatch] Applied Action AFK graph via NDMF "
                + $"avatar={avatarRoot.name}, mode={patch.actionMergeMode}, sourceController={sourceControllerName}, "
                + $"totalLayers={actionSlot.Layers.Count()}, appendedLayers={appendedLayerCount}, "
                + $"strippedOldAfkTransitions={strippedExistingAfkTransitions}, states={selectedStateCount}, "
                + $"lockEyesDuringAfk={patch.lockEyesDuringAfk}, lockedActionEyeStates={lockedActionEyeStates}, "
                + $"clips={retargetedClipCount}, copiedSourceCurves={copiedSourceCurves}, "
                + $"appendedMappedCurves={appendedMappedCurves}, enabledPhysBones={enabledPhysBoneCount}, "
                + $"resetBlendShapeCurves={resetBlendShapeCurveCount}", patch);

            var mutedFxLayers = new HashSet<string>(StringComparer.Ordinal);
            if (patch.mutedFxLayersDuringAfk != null)
            {
                foreach (var layerName in patch.mutedFxLayersDuringAfk)
                {
                    if (!string.IsNullOrWhiteSpace(layerName))
                        mutedFxLayers.Add(layerName);
                }
            }

            if ((patch.lockEyesDuringAfk || mutedFxLayers.Count > 0)
                && controllerContext.Controllers.TryGetValue(
                    VRCAvatarDescriptor.AnimLayerType.FX, out var fxSlot) && fxSlot != null)
            {
                GuardFxControllerForAfk(
                    fxSlot,
                    patch.lockEyesDuringAfk,
                    mutedFxLayers,
                    out var guardedFxEyeTrackingTransitions,
                    out var strippedFxAfkTransitions);

                Debug.Log($"[AfkMotionPatch] Applied FX AFK guard via NDMF "
                    + $"avatar={avatarRoot.name}, lockEyesDuringAfk={patch.lockEyesDuringAfk}, "
                    + $"mutedFxLayers=[{string.Join(", ", mutedFxLayers)}], "
                    + $"guardedFxEyeTrackingTransitions={guardedFxEyeTrackingTransitions}, "
                    + $"strippedFxAfkTransitions={strippedFxAfkTransitions}", patch);
            }
        }

        private static bool ApplySinglePatch(
            GameObject avatarRoot,
            AfkMotionPatch patch,
            VirtualControllerContext controllerContext,
            VirtualAnimatorController actionSlot,
            out int lockedActionEyeStates,
            out int strippedExistingAfkTransitions,
            out int selectedStateCount,
            out int appendedLayerCount,
            out int retargetedClipCount,
            out int copiedSourceCurves,
            out int appendedMappedCurves,
            out int enabledPhysBoneCount,
            out int resetBlendShapeCurveCount,
            out string sourceControllerName)
        {
            lockedActionEyeStates = 0;
            strippedExistingAfkTransitions = 0;
            selectedStateCount = 0;
            appendedLayerCount = 0;
            retargetedClipCount = 0;
            copiedSourceCurves = 0;
            appendedMappedCurves = 0;
            enabledPhysBoneCount = 0;
            resetBlendShapeCurveCount = 0;
            sourceControllerName = string.Empty;

            if (!AfkMotionSourceGraph.TryExtract(patch, out var sourceGraph, out var graphError))
            {
                ReportSourceError(patch, $"[AfkMotionPatch] Could not extract the source AFK graph for avatar={avatarRoot.name}: {graphError}");
                return false;
            }
            if (!sourceGraph.ValidateStateMotions(patch, out var motionError))
            {
                ReportSourceError(patch, $"[AfkMotionPatch] Invalid source state Motion configuration for avatar={avatarRoot.name}: {motionError}");
                return false;
            }
            if (!sourceGraph.EffectiveSourceClips(patch).Any())
            {
                ReportSourceError(patch, $"[AfkMotionPatch] The extracted source AFK graph has no AnimationClip Motion for avatar={avatarRoot.name}.");
                return false;
            }

            sourceControllerName = sourceGraph.Controller.name;
            var generatedController = controllerContext.CloneContext.Clone(
                sourceGraph.Controller, VRCAvatarDescriptor.AnimLayerType.Action);
            if (generatedController == null)
            {
                ReportSourceError(patch, $"[AfkMotionPatch] Could not clone Source Action Controller {sourceGraph.Controller.name}.");
                return false;
            }

            var layerGraphs = sourceGraph.Layers.ToDictionary(layer => layer.LayerIndex);
            var keptLayers = generatedController.Layers
                .Where(layer => layer.OriginalPhysicalLayerIndex.HasValue
                    && layerGraphs.ContainsKey(layer.OriginalPhysicalLayerIndex.Value))
                .ToList();

            if (keptLayers.Count != sourceGraph.Layers.Count)
            {
                ReportSourceError(patch, $"[AfkMotionPatch] Source AFK layer clone mismatch for avatar={avatarRoot.name}: expected={sourceGraph.Layers.Count}, actual={keptLayers.Count}.");
                return false;
            }

            var privateMotions = new Dictionary<Motion, VirtualMotion>();
            foreach (var layer in keptLayers)
            {
                var layerIndex = layer.OriginalPhysicalLayerIndex.Value;
                var layerGraph = layerGraphs[layerIndex];
                var selectedVirtualStates = layerGraph.States
                    .Select(controllerContext.Clone)
                    .Where(state => state != null)
                    .ToHashSet();
                foreach (var sourceState in layerGraph.States)
                {
                    var virtualState = controllerContext.Clone(sourceState);
                    if (virtualState != null)
                    {
                        if (sourceState == layerGraph.NeutralState)
                        {
                            virtualState.Motion = null;
                            virtualState.Behaviours = ImmutableList<StateMachineBehaviour>.Empty;
                            continue;
                        }

                        try
                        {
                            virtualState.Motion = AfkMotionPatchEditorUtil.CloneSourceMotion(
                                sourceGraph.ResolveMotion(patch, sourceState), privateMotions,
                                controllerContext.CloneContext, patch.stripAnimationEvents);
                        }
                        catch (Exception exception)
                        {
                            ReportSourceError(patch, $"[AfkMotionPatch] Could not privately clone source Motion on {sourceGraph.GetStatePath(sourceState)}: {exception.Message}");
                            return false;
                        }
                        if (!TryRestoreCrossPlayableLayerControls(sourceState.behaviours, virtualState.Behaviours,
                                out var stateBehaviours, out var behaviourError))
                        {
                            ReportSourceError(patch, $"[AfkMotionPatch] Could not preserve source state behaviours on {sourceGraph.GetStatePath(sourceState)}: {behaviourError}");
                            return false;
                        }
                        virtualState.Behaviours = stateBehaviours;
                        if (patch.lockEyesDuringAfk
                            && EnsureAfkStateLocksEyeTracking(virtualState, layerGraph.PreExitStates.Contains(sourceState)))
                        {
                            lockedActionEyeStates++;
                        }
                    }
                }
                foreach (var sourceStateMachine in layerGraph.StateMachines)
                {
                    var virtualStateMachine = controllerContext.Clone(sourceStateMachine);
                    if (virtualStateMachine != null)
                    {
                        if (!TryRestoreCrossPlayableLayerControls(sourceStateMachine.behaviours, virtualStateMachine.Behaviours,
                                out var stateMachineBehaviours, out var behaviourError))
                        {
                            ReportSourceError(patch, $"[AfkMotionPatch] Could not preserve source state-machine behaviours on {sourceStateMachine.name}: {behaviourError}");
                            return false;
                        }
                        virtualStateMachine.Behaviours = stateMachineBehaviours;
                    }
                }

                var selectedVirtualTransitions = layerGraph.Transitions
                    .Select(transition => CloneTransition(controllerContext, transition))
                    .Where(transition => transition != null)
                    .ToHashSet();
                var virtualEntry = controllerContext.Clone(layerGraph.NeutralState);
                PruneLayer(layer, selectedVirtualStates, selectedVirtualTransitions, virtualEntry);
                selectedStateCount += selectedVirtualStates.Count;
            }

            generatedController.Layers = keptLayers;
            var usedParameters = sourceGraph.GetUsedParameterNames(patch);
            var declaredParameters = generatedController.Parameters.Keys.ToHashSet(StringComparer.Ordinal);
            foreach (var layer in keptLayers)
                CollectVirtualLayerParameters(layer, usedParameters, declaredParameters);
            generatedController.Parameters = generatedController.Parameters
                .Where(pair => usedParameters.Contains(pair.Key))
                .ToImmutableDictionary();
            generatedController.Name = $"AfkMotionPatch_{sourceGraph.Controller.name}_{avatarRoot.name}";

            var retargetedMotions = new HashSet<VirtualMotion>();
            var animatedTransformPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var layer in keptLayers)
            {
                foreach (var state in EnumerateStates(layer.StateMachine))
                {
                    RetargetMotion(state.Motion, avatarRoot, patch, retargetedMotions, animatedTransformPaths,
                        ref retargetedClipCount, ref copiedSourceCurves, ref appendedMappedCurves);
                }
                foreach (var motion in layer.SyncedLayerMotionOverrides.Values)
                {
                    RetargetMotion(motion, avatarRoot, patch, retargetedMotions, animatedTransformPaths,
                        ref retargetedClipCount, ref copiedSourceCurves, ref appendedMappedCurves);
                }
            }

            enabledPhysBoneCount = AfkMotionPatchEditorUtil.EnableAnimationOnAffectedPhysBones(
                avatarRoot, animatedTransformPaths);

            resetBlendShapeCurveCount = AfkMotionPatchEditorUtil.EnsureExitClipsResetBlendShapes(
                retargetedMotions.OfType<VirtualClip>(), avatarRoot);

            appendedLayerCount = keptLayers.Count;

            if (patch.actionMergeMode == AfkMotionPatch.ActionMergeMode.PreserveExistingAction
                && actionSlot.Layers != null && actionSlot.Layers.Any())
            {
                var existingLayers = actionSlot.Layers.ToList();
                var usedLayerNames = new HashSet<string>(
                    existingLayers.Select(l => l.Name ?? string.Empty), StringComparer.Ordinal);

                foreach (var existingLayer in existingLayers)
                {
                    strippedExistingAfkTransitions += StripAfkEntryTransitions(existingLayer.StateMachine);
                }

                foreach (var appendedLayer in keptLayers)
                {
                    if (appendedLayer.OriginalPhysicalLayerIndex == 0 && appendedLayer.DefaultWeight <= 0.0001f)
                    {
                        appendedLayer.DefaultWeight = 1f;
                    }
                    var candidateName = string.IsNullOrEmpty(appendedLayer.Name)
                        ? "AFK Motion Patch"
                        : appendedLayer.Name;
                    if (usedLayerNames.Contains(candidateName))
                    {
                        candidateName = EnsureUniqueLayerName(candidateName + " (AFK)", usedLayerNames);
                    }
                    appendedLayer.Name = candidateName;
                    usedLayerNames.Add(candidateName);
                }

                var mergedParameters = actionSlot.Parameters != null
                    ? actionSlot.Parameters.ToBuilder()
                    : ImmutableDictionary.CreateBuilder<string, AnimatorControllerParameter>();
                foreach (var pair in generatedController.Parameters)
                {
                    if (!mergedParameters.ContainsKey(pair.Key))
                    {
                        mergedParameters[pair.Key] = pair.Value;
                    }
                }

                actionSlot.Parameters = mergedParameters.ToImmutable();
                actionSlot.Layers = existingLayers.Concat(keptLayers).ToList();
            }
            else
            {
                actionSlot.Name = generatedController.Name;
                actionSlot.Parameters = generatedController.Parameters;
                actionSlot.Layers = generatedController.Layers;
            }

            return true;
        }

        private static bool EnsureAfkStateLocksEyeTracking(VirtualState state, bool isPreExitState)
        {
            if (state == null) return false;
            var behaviours = state.Behaviours ?? ImmutableList<StateMachineBehaviour>.Empty;

            // Leave explicit eye-tracking restore states (e.g. "Restore Tracking AFK") untouched.
            if (behaviours.OfType<VRCAnimatorTrackingControl>()
                .Any(c => c && c.trackingEyes == VRC_AnimatorTrackingControl.TrackingType.Tracking))
            {
                return false;
            }

            // For post-exit states (after AFK == false), only lock eye tracking when the state
            // still animates BlendShapes (e.g. AFK_Outro). Neutral blend-out states stay untouched.
            if (!isPreExitState && !HasBlendShapeCurves(state.Motion))
            {
                return false;
            }

            // Already explicitly locked to Animation.
            if (behaviours.OfType<VRCAnimatorTrackingControl>()
                .Any(c => c && c.trackingEyes == VRC_AnimatorTrackingControl.TrackingType.Animation))
            {
                return false;
            }

            var existingNoChange = behaviours.OfType<VRCAnimatorTrackingControl>()
                .FirstOrDefault(c => c && c.trackingEyes == VRC_AnimatorTrackingControl.TrackingType.NoChange);
            if (existingNoChange != null)
            {
                existingNoChange.trackingEyes = VRC_AnimatorTrackingControl.TrackingType.Animation;
                return true;
            }

            var trackingControl = ScriptableObject.CreateInstance<VRCAnimatorTrackingControl>();
            trackingControl.name = "AfkMotionPatch_LockEyeTracking";
            trackingControl.trackingEyes = VRC_AnimatorTrackingControl.TrackingType.Animation;
            state.Behaviours = behaviours.Add(trackingControl);
            return true;
        }

        private static bool HasBlendShapeCurves(VirtualMotion motion)
        {
            return HasBlendShapeCurves(motion, new HashSet<VirtualMotion>());
        }

        private static bool HasBlendShapeCurves(VirtualMotion motion, HashSet<VirtualMotion> visited)
        {
            if (motion == null || !visited.Add(motion)) return false;
            switch (motion)
            {
                case VirtualClip clip:
                    return clip.GetFloatCurveBindings().Any(b =>
                        b.type == typeof(SkinnedMeshRenderer)
                        && b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal));
                case VirtualBlendTree tree:
                    return tree.Children.Any(c => HasBlendShapeCurves(c.Motion, visited));
                default:
                    return false;
            }
        }

        internal static void GuardFxControllerForAfk(
            VirtualAnimatorController fxController,
            bool lockEyesDuringAfk,
            IEnumerable<string> mutedFxLayers,
            out int guardedEyeTrackingTransitions,
            out int strippedFxAfkTransitions)
        {
            guardedEyeTrackingTransitions = 0;
            strippedFxAfkTransitions = 0;
            if (fxController == null || fxController.Layers == null) return;

            var mutedLayerSet = new HashSet<string>(StringComparer.Ordinal);
            if (mutedFxLayers != null)
            {
                foreach (var layerName in mutedFxLayers)
                {
                    if (!string.IsNullOrWhiteSpace(layerName))
                        mutedLayerSet.Add(layerName);
                }
            }

            if (!lockEyesDuringAfk && mutedLayerSet.Count == 0) return;

            foreach (var layer in fxController.Layers)
            {
                if (layer?.StateMachine == null) continue;

                if (mutedLayerSet.Count > 0
                    && !string.IsNullOrEmpty(layer.Name)
                    && mutedLayerSet.Contains(layer.Name))
                {
                    strippedFxAfkTransitions += StripAfkEntryTransitions(layer.StateMachine);
                }

                if (!lockEyesDuringAfk) continue;

                var eyeTrackingRestoreStates = EnumerateStates(layer.StateMachine)
                    .Where(HasEyeTrackingRestoreBehaviour)
                    .ToHashSet();
                if (eyeTrackingRestoreStates.Count == 0) continue;

                guardedEyeTrackingTransitions += InjectAfkFalseOnTransitionsToStates(
                    layer.StateMachine, eyeTrackingRestoreStates);
            }

            if (guardedEyeTrackingTransitions > 0)
            {
                var parameters = fxController.Parameters != null
                    ? fxController.Parameters.ToBuilder()
                    : ImmutableDictionary.CreateBuilder<string, AnimatorControllerParameter>();
                if (!parameters.ContainsKey(AfkMotionSourceGraph.AfkParameterName))
                {
                    parameters[AfkMotionSourceGraph.AfkParameterName] = new AnimatorControllerParameter
                    {
                        name = AfkMotionSourceGraph.AfkParameterName,
                        type = AnimatorControllerParameterType.Bool,
                        defaultBool = false
                    };
                    fxController.Parameters = parameters.ToImmutable();
                }
            }
        }

        private static bool HasEyeTrackingRestoreBehaviour(VirtualState state)
        {
            if (state?.Behaviours == null) return false;
            return state.Behaviours.OfType<VRCAnimatorTrackingControl>()
                .Any(c => c && c.trackingEyes == VRC_AnimatorTrackingControl.TrackingType.Tracking);
        }

        private static int InjectAfkFalseOnTransitionsToStates(
            VirtualStateMachine stateMachine, HashSet<VirtualState> targetStates)
        {
            if (stateMachine == null) return 0;
            var guarded = 0;

            foreach (var transition in stateMachine.AnyStateTransitions)
            {
                if (TryInjectAfkFalseCondition(transition, targetStates)) guarded++;
            }
            foreach (var transition in stateMachine.EntryTransitions)
            {
                if (TryInjectAfkFalseCondition(transition, targetStates)) guarded++;
            }
            foreach (var child in stateMachine.States)
            {
                var state = child.State;
                if (state == null) continue;
                foreach (var transition in state.Transitions)
                {
                    if (TryInjectAfkFalseCondition(transition, targetStates)) guarded++;
                }
            }
            if (stateMachine.StateMachineTransitions != null)
            {
                foreach (var pair in stateMachine.StateMachineTransitions)
                {
                    foreach (var transition in pair.Value)
                    {
                        if (TryInjectAfkFalseCondition(transition, targetStates)) guarded++;
                    }
                }
            }
            foreach (var childMachine in stateMachine.StateMachines)
            {
                if (childMachine.StateMachine != null)
                    guarded += InjectAfkFalseOnTransitionsToStates(childMachine.StateMachine, targetStates);
            }

            return guarded;
        }

        private static bool TryInjectAfkFalseCondition(
            VirtualTransitionBase transition, HashSet<VirtualState> targetStates)
        {
            if (transition == null || transition.DestinationState == null) return false;
            if (!targetStates.Contains(transition.DestinationState)) return false;

            var conditions = transition.Conditions ?? ImmutableList<AnimatorCondition>.Empty;
            if (conditions.Any(c => string.Equals(c.parameter, AfkMotionSourceGraph.AfkParameterName, StringComparison.Ordinal)))
            {
                return false;
            }

            transition.Conditions = conditions.Add(new AnimatorCondition
            {
                mode = AnimatorConditionMode.IfNot,
                parameter = AfkMotionSourceGraph.AfkParameterName,
                threshold = 0f
            });
            return true;
        }

        private static string EnsureUniqueLayerName(string baseName, HashSet<string> usedNames)
        {
            if (!usedNames.Contains(baseName)) return baseName;
            for (var i = 2; i < 1000; i++)
            {
                var candidate = $"{baseName} {i}";
                if (!usedNames.Contains(candidate)) return candidate;
            }
            return baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        internal static int StripAfkEntryTransitions(VirtualStateMachine stateMachine)
        {
            if (stateMachine == null) return 0;
            var stripped = 0;

            var keptAny = new List<VirtualStateTransition>();
            foreach (var transition in stateMachine.AnyStateTransitions)
            {
                if (IsAfkTrueTransition(transition)) stripped++;
                else keptAny.Add(transition);
            }
            if (keptAny.Count != stateMachine.AnyStateTransitions.Count)
                stateMachine.AnyStateTransitions = keptAny.ToImmutableList();

            var keptEntry = new List<VirtualTransition>();
            foreach (var transition in stateMachine.EntryTransitions)
            {
                if (IsAfkTrueTransition(transition)) stripped++;
                else keptEntry.Add(transition);
            }
            if (keptEntry.Count != stateMachine.EntryTransitions.Count)
                stateMachine.EntryTransitions = keptEntry.ToImmutableList();

            foreach (var child in stateMachine.States)
            {
                var state = child.State;
                if (state == null) continue;
                var keptStateTransitions = new List<VirtualStateTransition>();
                foreach (var transition in state.Transitions)
                {
                    if (IsAfkTrueTransition(transition)) stripped++;
                    else keptStateTransitions.Add(transition);
                }
                if (keptStateTransitions.Count != state.Transitions.Count)
                    state.Transitions = keptStateTransitions.ToImmutableList();
            }

            if (stateMachine.StateMachineTransitions != null && stateMachine.StateMachineTransitions.Count > 0)
            {
                var updatedSmTransitions = stateMachine.StateMachineTransitions.ToBuilder();
                var changed = false;
                foreach (var pair in stateMachine.StateMachineTransitions)
                {
                    var kept = new List<VirtualTransition>();
                    foreach (var transition in pair.Value)
                    {
                        if (IsAfkTrueTransition(transition)) stripped++;
                        else kept.Add(transition);
                    }
                    if (kept.Count != pair.Value.Count)
                    {
                        updatedSmTransitions[pair.Key] = kept.ToImmutableList();
                        changed = true;
                    }
                }
                if (changed) stateMachine.StateMachineTransitions = updatedSmTransitions.ToImmutable();
            }

            foreach (var childMachine in stateMachine.StateMachines)
            {
                if (childMachine.StateMachine != null)
                    stripped += StripAfkEntryTransitions(childMachine.StateMachine);
            }

            return stripped;
        }

        private static bool IsAfkTrueTransition(VirtualTransitionBase transition)
        {
            if (transition == null || transition.Conditions == null) return false;
            return transition.Conditions.Any(c =>
                c.parameter == AfkMotionSourceGraph.AfkParameterName
                && c.mode == AnimatorConditionMode.If);
        }

        private static void ReportSourceError(AfkMotionPatch patch, string message)
        {
            Debug.LogError(message, patch);
        }

        private static bool TryRestoreCrossPlayableLayerControls(
            StateMachineBehaviour[] sourceBehaviours, ImmutableList<StateMachineBehaviour> clonedBehaviourList,
            out ImmutableList<StateMachineBehaviour> restored, out string error)
        {
            restored = clonedBehaviourList;
            error = null;
            if (sourceBehaviours.Length != clonedBehaviourList.Count)
            {
                error = $"behaviour count changed during virtualization (source={sourceBehaviours.Length}, cloned={clonedBehaviourList.Count})";
                return false;
            }

            var clonedBehaviours = clonedBehaviourList.ToArray();
            var used = new bool[clonedBehaviours.Length];
            var ordered = new List<StateMachineBehaviour>(sourceBehaviours.Length);
            foreach (var sourceBehaviour in sourceBehaviours)
            {
                var match = -1;
                for (var index = 0; index < clonedBehaviours.Length; index++)
                {
                    if (used[index] || !clonedBehaviours[index] || !sourceBehaviour
                        || clonedBehaviours[index].GetType() != sourceBehaviour.GetType()) continue;
                    match = index;
                    break;
                }
                if (match < 0)
                {
                    error = $"behaviour type could not be matched: {(sourceBehaviour ? sourceBehaviour.GetType().FullName : "null")}";
                    return false;
                }
                used[match] = true;
                if (sourceBehaviour is VRCAnimatorLayerControl control
                    && !string.Equals(control.playable.ToString(), "Action", StringComparison.Ordinal))
                {
                    var rawClone = UnityEngine.Object.Instantiate(sourceBehaviour);
                    rawClone.name = sourceBehaviour.name;
                    ordered.Add(rawClone);
                }
                else
                    ordered.Add(clonedBehaviours[match]);
            }
            restored = ordered.ToImmutableList();
            return true;
        }

        private static VirtualTransitionBase CloneTransition(VirtualControllerContext controllerContext,
            AnimatorTransitionBase transition)
        {
            switch (transition)
            {
                case AnimatorStateTransition stateTransition:
                    return controllerContext.Clone(stateTransition);
                case AnimatorTransition stateMachineTransition:
                    return controllerContext.Clone(stateMachineTransition);
                default:
                    return null;
            }
        }

        private static void PruneLayer(VirtualLayer layer, HashSet<VirtualState> selectedVirtualStates,
            HashSet<VirtualTransitionBase> selectedVirtualTransitions, VirtualState virtualEntry)
        {
            if (layer.StateMachine == null) return;
            PruneStateMachine(layer.StateMachine, selectedVirtualStates, selectedVirtualTransitions);

            if (virtualEntry != null)
            {
                layer.StateMachine.DefaultState = virtualEntry;
            }

            selectedVirtualStates = EnumerateStates(layer.StateMachine).ToHashSet();
            layer.SyncedLayerMotionOverrides = layer.SyncedLayerMotionOverrides
                .Where(pair => selectedVirtualStates.Contains(pair.Key))
                .ToImmutableDictionary();
            layer.SyncedLayerBehaviourOverrides = layer.SyncedLayerBehaviourOverrides
                .Where(pair => selectedVirtualStates.Contains(pair.Key))
                .ToImmutableDictionary();
        }

        private static bool PruneStateMachine(VirtualStateMachine stateMachine,
            HashSet<VirtualState> selectedVirtualStates, HashSet<VirtualTransitionBase> selectedVirtualTransitions)
        {
            var keptChildren = new List<VirtualStateMachine.VirtualChildStateMachine>();
            foreach (var child in stateMachine.StateMachines)
            {
                if (child.StateMachine != null && PruneStateMachine(
                        child.StateMachine, selectedVirtualStates, selectedVirtualTransitions))
                    keptChildren.Add(child);
            }
            stateMachine.StateMachines = keptChildren.ToImmutableList();

            var keptStates = stateMachine.States
                .Where(child => child.State != null && selectedVirtualStates.Contains(child.State))
                .ToImmutableList();
            stateMachine.States = keptStates;

            var selectedStatesInMachine = keptStates.Where(child => child.State != null).Select(child => child.State).ToHashSet();
            var selectedMachines = keptChildren.Select(child => child.StateMachine).ToHashSet();
            foreach (var child in keptStates)
            {
                child.State.Transitions = child.State.Transitions
                    .Where(selectedVirtualTransitions.Contains)
                    .ToImmutableList();
            }

            stateMachine.AnyStateTransitions = stateMachine.AnyStateTransitions
                .Where(selectedVirtualTransitions.Contains)
                .ToImmutableList();
            stateMachine.EntryTransitions = stateMachine.EntryTransitions
                .Where(selectedVirtualTransitions.Contains)
                .ToImmutableList();
            stateMachine.StateMachineTransitions = stateMachine.StateMachineTransitions
                .Where(pair => selectedMachines.Contains(pair.Key))
                .ToImmutableDictionary(
                    pair => pair.Key,
                    pair => pair.Value.Where(selectedVirtualTransitions.Contains).ToImmutableList());

            if (stateMachine.DefaultState == null || !selectedStatesInMachine.Contains(stateMachine.DefaultState))
                stateMachine.DefaultState = null;

            return keptStates.Count() > 0 || keptChildren.Count > 0;
        }

        private static IEnumerable<VirtualState> EnumerateStates(VirtualStateMachine root)
        {
            if (root == null) yield break;
            foreach (var child in root.States)
                if (child.State != null) yield return child.State;
            foreach (var child in root.StateMachines)
                foreach (var state in EnumerateStates(child.StateMachine)) yield return state;
        }

        private static void CollectVirtualLayerParameters(VirtualLayer layer, HashSet<string> used,
            HashSet<string> declared)
        {
            CollectVirtualStateMachineParameters(layer.StateMachine, used, declared);
        }

        private static void CollectVirtualStateMachineParameters(VirtualStateMachine stateMachine,
            HashSet<string> used, HashSet<string> declared)
        {
            if (stateMachine == null) return;
            foreach (var behaviour in stateMachine.Behaviours)
                CollectBehaviourParameters(behaviour, used, declared);
            foreach (var child in stateMachine.States)
            {
                var state = child.State;
                if (state == null) continue;
                if (!string.IsNullOrEmpty(state.SpeedParameter)) used.Add(state.SpeedParameter);
                if (!string.IsNullOrEmpty(state.MirrorParameter)) used.Add(state.MirrorParameter);
                if (!string.IsNullOrEmpty(state.CycleOffsetParameter)) used.Add(state.CycleOffsetParameter);
                if (!string.IsNullOrEmpty(state.TimeParameter)) used.Add(state.TimeParameter);
                CollectVirtualMotionParameters(state.Motion, used);
                foreach (var behaviour in state.Behaviours)
                    CollectBehaviourParameters(behaviour, used, declared);
            }
            foreach (var child in stateMachine.StateMachines)
                CollectVirtualStateMachineParameters(child.StateMachine, used, declared);
        }

        private static void CollectVirtualMotionParameters(VirtualMotion motion, HashSet<string> used)
        {
            if (!(motion is VirtualBlendTree tree)) return;
            if (!string.IsNullOrEmpty(tree.BlendParameter)) used.Add(tree.BlendParameter);
            if (!string.IsNullOrEmpty(tree.BlendParameterY)) used.Add(tree.BlendParameterY);
            foreach (var child in tree.Children)
            {
                if (tree.BlendType == BlendTreeType.Direct && !string.IsNullOrEmpty(child.DirectBlendParameter))
                    used.Add(child.DirectBlendParameter);
                CollectVirtualMotionParameters(child.Motion, used);
            }
        }

        private static void CollectBehaviourParameters(StateMachineBehaviour behaviour,
            HashSet<string> used, HashSet<string> declared)
        {
            if (!behaviour) return;
            using (var serialized = new SerializedObject(behaviour))
            {
                var property = serialized.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType == SerializedPropertyType.String
                        && declared.Contains(property.stringValue)) used.Add(property.stringValue);
                }
            }
        }

        private static void RetargetMotion(VirtualMotion motion, GameObject avatarRoot, AfkMotionPatch patch,
            ISet<VirtualMotion> visited, ISet<string> animatedTransformPaths,
            ref int clipCount, ref int copiedSourceCurves, ref int appendedMappedCurves)
        {
            if (motion == null || !visited.Add(motion)) return;
            switch (motion)
            {
                case VirtualClip clip:
                    clipCount++;
                    AfkMotionPatchEditorUtil.RetargetVirtualClipInPlace(clip, avatarRoot, patch,
                        out var copied, out var appended);
                    copiedSourceCurves += copied;
                    appendedMappedCurves += appended;
                    foreach (var binding in clip.GetFloatCurveBindings())
                        if (binding.type == typeof(Transform)) animatedTransformPaths.Add(binding.path);
                    RetargetMotion(clip.AdditiveReferencePoseClip, avatarRoot, patch, visited, animatedTransformPaths,
                        ref clipCount, ref copiedSourceCurves, ref appendedMappedCurves);
                    break;
                case VirtualBlendTree blendTree:
                    foreach (var child in blendTree.Children)
                        RetargetMotion(child.Motion, avatarRoot, patch, visited, animatedTransformPaths,
                            ref clipCount, ref copiedSourceCurves, ref appendedMappedCurves);
                    break;
            }
        }
    }

    [RunsOnPlatforms(WellKnownPlatforms.VRChatAvatar30)]
    internal sealed class AfkMotionPatchCleanupPass : Pass<AfkMotionPatchCleanupPass>
    {
        protected override void Execute(nadena.dev.ndmf.BuildContext context)
        {
            foreach (var patch in context.AvatarRootObject.GetComponentsInChildren<AfkMotionPatch>(true))
            {
                if (patch != null) UnityEngine.Object.DestroyImmediate(patch);
            }
        }
    }

}
#endif
