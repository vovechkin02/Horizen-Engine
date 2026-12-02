using System;
using System.Collections.Generic;
using System.Linq;
using Horizen.Characters;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using UnityEngine;
using static Horizen.Entities.LuaValues;
using Object = UnityEngine.Object;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private readonly Dictionary<ulong, RemoteVisual> remoteVisuals = new Dictionary<ulong, RemoteVisual>();

        private sealed class RemoteVisual
        {
            internal NetworkRecipeProxy Proxy;
            internal ResourceScope Lifetime;
            internal string Description;
            internal string Status = "loading";
            internal RecipeVisualInstance Instance;
        }

        /// <summary>Samples native public presentation independently of private idle-state checkpoints.</summary>
        private void SampleRecipePresentation(RecipeSimulation simulation, bool force = false)
        {
            if (!force && scheduler.RealTime < simulation.NextVisualSample) return;
            simulation.NextVisualSample = scheduler.RealTime + 0.1;
            try { SampleRecipeVisualCore(simulation, force); }
            catch (Exception error)
            {
                if (!simulation.VisualWarning) { simulation.VisualWarning = true; log.Warning("Recipe presentation sample failed: " + error.Message); }
                if (simulation.Proxy != null && simulation.Proxy.IsSpawned && simulation.Proxy.IsServer)
                    try { simulation.Proxy.PublishVisual("", null); } catch (Exception) { }
            }
        }

        private void SampleRecipeVisualCore(RecipeSimulation simulation, bool force)
        {
            var record = simulation.Record;
            var definitions = record.Definition?.ModelList();
            var models = record.Entity.Object.GetComponent<ModelManager>();
            var active = models?.ActiveModel ?? (record.ConstructionModels.Length == 1 ? record.ConstructionModels[0] : null);
            var modelIndex = Array.IndexOf(record.ConstructionModels, active);
            var animator = active == null ? null : active.GetComponent<Animator>();
            if (animator == null && active != null) animator = active.GetComponentInChildren<Animator>(true);
            var inventory = record.Entity.Object.GetComponent<InventoryBase>();
            // Mount transforms are captured at topology changes, not every animated frame.
            var key = active == null ? "none" : active.GetEntityId().ToString();
            key += ":" + record.Entity.Object.transform.localScale.ToString("G9");
            if (inventory != null)
                for (var slot = 0; slot < Math.Min(inventory.SlotCount, 128); slot++)
                {
                    var item = inventory.GetActiveCharacterItem(slot);
                    if (item != null) key += ":" + slot + "=" + item.GetEntityId();
                }
            if (force || key != simulation.VisualKey)
            {
                simulation.VisualKey = key;
                simulation.VisualDescription = "";
                try
                {
                    if (definitions != null && active != null && modelIndex >= 0 && modelIndex < definitions.Length && active.transform.parent == record.Entity.Object.transform)
                    {
                        var definition = definitions[modelIndex];
                        var frame = new RecipeVisualFrame
                        {
                            body = RecipeVisualFrame.FromTransform(definition.model, definition.animator, ".", active.transform),
                            scale = record.Entity.Object.transform.localScale,
                            equipment = record.Inventory.RemoteEquipment(active.transform)
                        };
                        simulation.VisualDescription = RecipeVisualFrame.Encode(frame);
                    }
                }
                catch (Exception error) { log.Warning("Recipe visual description unavailable; using carrier fallback: " + error.Message); }
            }
            simulation.Proxy.PublishVisual(simulation.VisualDescription, animator, active == null ? null : active.transform,
                record.Locomotion.GetAbility<Opsive.UltimateCharacterController.Character.Abilities.Ragdoll>()?.IsActive == true);
            simulation.VisualWarning = false;
        }

        private void PollRemoteVisuals()
        {
            foreach (var pair in remoteVisuals.ToArray())
            {
                var entry = pair.Value;
                if (wireScope == null || wireScope.IsDisposed || entry.Proxy == null || !entry.Proxy.IsSpawned || !TryFind(pair.Key, out var current) || current != entry.Proxy.NetworkObject || entry.Description != entry.Proxy.VisualDescription)
                {
                    ReleaseRemoteVisual(entry);
                    remoteVisuals.Remove(pair.Key);
                }
            }
            if (manager == null || manager.IsServer || !wireReady || wireScope == null || wireScope.IsDisposed) return;
            foreach (var proxy in announcedRecipes.Values.ToArray())
            {
                if (remoteVisuals.Count >= 32 || remoteVisuals.Values.Count(value => value.Status == "loading") >= 4) break;
                if (proxy == null || !proxy.IsSpawned || remoteVisuals.ContainsKey(proxy.NetworkObjectId) || string.IsNullOrEmpty(proxy.VisualDescription)) continue;
                var entry = new RemoteVisual { Proxy = proxy, Description = proxy.VisualDescription };
                remoteVisuals.Add(proxy.NetworkObjectId, entry);
                try { BeginRemoteVisual(entry); }
                catch (Exception error) { FailRemoteVisual(entry, error.Message); }
            }
        }

        private void BeginRemoteVisual(RemoteVisual entry)
        {
            var frame = RecipeVisualFrame.Parse(entry.Description);
            var lifetime = wireScope.CreateChild("remote-recipe-visual");
            entry.Lifetime = lifetime;
            var requests = new Dictionary<(string Address, string Type), LuaOperation>();
            void Load(RecipeVisualFrame.Part part)
            {
                var key = (part.address, "prefab");
                if (!requests.ContainsKey(key)) requests.Add(key, assets.Load(key.Item1, key.Item2, lifetime));
                if (!string.IsNullOrEmpty(part.controller))
                {
                    key = (part.controller, "animatorController");
                    if (!requests.ContainsKey(key)) requests.Add(key, assets.Load(key.Item1, key.Item2, lifetime));
                }
            }
            Load(frame.body);
            foreach (var gear in frame.equipment) { Load(gear.visual); foreach (var part in gear.attachments) Load(part); }
            var deadline = scheduler.RealTime + 30;
            var committed = false;
            scheduler.CreateOperation(lifetime, operation =>
            {
                if (entry.Proxy == null || !entry.Proxy.IsSpawned || entry.Proxy.VisualDescription != entry.Description || wireScope == null || wireScope.IsDisposed || scheduler.RealTime >= deadline)
                    throw new InvalidOperationException("Observer visual load was superseded or timed out.");
                foreach (var request in requests.Values) if (!RecipeReady(request)) return;
                Object Resolve(string address, string type) => assets.Resolve(requests[(address, type)].Result).Value as Object;
                var instance = new RecipeVisualInstance(entry.Proxy.transform, frame, Resolve);
                lifetime.Track(instance);
                operation.RequireCommit();
                entry.Proxy.InstallVisual(entry.Description, instance);
                entry.Instance = instance;
                entry.Status = "ready";
                committed = true;
                operation.Complete(DynValue.True);
            }, () =>
            {
                if (!committed && !lifetime.IsDisposed)
                    FailRemoteVisual(entry, "Asset load, prefab validation or native presentation construction failed.");
            });
        }

        private void FailRemoteVisual(RemoteVisual entry, string reason)
        {
            entry.Status = "fallback";
            ReleaseRemoteVisual(entry);
            log.Warning("Remote recipe presentation fallback: " + reason);
        }

        private void ReleaseRemoteVisual(RemoteVisual entry)
        {
            if (entry.Proxy != null) entry.Proxy.ClearVisual();
            var lifetime = entry.Lifetime;
            entry.Lifetime = null;
            entry.Instance = null;
            if (lifetime != null && !lifetime.IsDisposed)
                try { lifetime.Dispose(); } catch (Exception error) { log.Warning("Remote presentation cleanup: " + error.Message); }
        }

        private void StopRemoteVisuals()
        {
            foreach (var entry in remoteVisuals.Values.ToArray()) ReleaseRemoteVisual(entry);
            remoteVisuals.Clear();
        }

        private DynValue GetRecipePresentation(NetworkRecipeProxy proxy)
        {
            var description = proxy.VisualDescription;
            var status = string.IsNullOrEmpty(description) ? "fallback" : proxy.IsServer ? "server" : remoteVisuals.TryGetValue(proxy.NetworkObjectId, out var entry) && entry.Description == description ? entry.Status : "loading";
            var result = Row(("status", DynValue.NewString(status)), ("digest", DynValue.NewString(NetworkRecipeProxy.VisualDigest(description)))).Table;
            if (!string.IsNullOrEmpty(description))
            {
                var frame = RecipeVisualFrame.Parse(description);
                result.Set("body", DynValue.NewString(frame.body.address));
                result.Set("equipment", List(frame.equipment.Select(gear => Row(("slot", DynValue.NewNumber(gear.visual.slot)), ("model", DynValue.NewString(gear.visual.address)), ("mount", DynValue.NewString(gear.visual.mount)), ("attachments", DynValue.NewNumber(gear.attachments.Length))))));
            }
            var animation = proxy.AnimationDescription;
            if (!string.IsNullOrEmpty(animation))
            {
                var frame = JsonUtility.FromJson<RecipeAnimatorFrame>(animation);
                if (frame != null && frame.visualDigest == NetworkRecipeProxy.VisualDigest(description))
                {
                    result.Set("animationParameters", DynValue.NewNumber(frame.parameters?.Length ?? 0));
                    result.Set("ragdollBones", DynValue.NewNumber(frame.bones?.Length ?? 0));
                }
            }
            return DynValue.NewTable(result);
        }
    }
}
