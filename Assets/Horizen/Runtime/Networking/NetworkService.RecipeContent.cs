using System;
using System.Linq;
using Horizen.Lifetimes;
using Horizen.Networking.Characters;
using Horizen.Persistence;
using MoonSharp.Interpreter;
using Opsive.UltimateCharacterController.Character;
using Opsive.UltimateCharacterController.Inventory;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Networking
{
    internal sealed partial class NetworkService
    {
        private void RegisterRecipeContent(Table module)
        {
            Bind(module, "addItem", 2, 2, a => AddRecipeItem(RequireSimulation(a[0]), a[1]));
            Bind(module, "removeInstance", 2, 2, a =>
            {
                var simulation = RequireSimulation(a[0]);
                RequireContentMutation(simulation);
                var result = simulation.Record.Inventory.RemoveNetworkInstance(a[1], simulation.Permit);
                SampleRecipePresentation(simulation, true);
                return result;
            });
            Bind(module, "setModel", 2, 2, a => SetRecipeModel(RequireSimulation(a[0]), Gameplay.StageNineValues.Integer(a[1], 1, 16)));
        }

        private void RequireContentMutation(RecipeSimulation simulation, bool committing = false)
        {
            ExecutionPolicy.RequireGlobalMutation("Network.Recipes.content");
            simulation.Permit.Require(simulation.Record);
            if (sceneBusy() || sceneChange != null || sceneFault || simulation.Proxy == null || !TryGetRecipeSimulation(simulation.Proxy.NetworkObject, out var current) || current != simulation ||
                controls.Values.Any(value => value.Object == simulation.Proxy.NetworkObject) || controlQuarantine.ContainsKey(simulation.Proxy.NetworkObject) ||
                !simulation.Record.Control.MutationReady || !simulation.Record.Locomotion.Alive || simulation.Record.Locomotion.Moving || simulation.Record.Locomotion.ActiveItemAbilityCount != 0 ||
                simulation.Record.Control.Abilities().Any(value => value.IsActive) || simulation.Record.Control.Effects().Any(value => value.IsActive))
                throw new InvalidOperationException("Recipe content mutation requires an idle unpossessed authoritative simulation and stable scene.");
            if (!committing && simulation.ContentOperation != null && !simulation.ContentOperation.IsDone) throw new InvalidOperationException("Another recipe content operation is pending.");
        }

        /// <summary>Builds new server-local native equipment using the same validated private recipe path as initial spawn.</summary>
        private DynValue AddRecipeItem(RecipeSimulation simulation, DynValue input)
        {
            RequireContentMutation(simulation);
            if (!simulation.Record.Inventory.Available || simulation.Record.Inventory.GeneratedItemCount >= 16) throw new InvalidOperationException("Recipe inventory unavailable or full.");
            // Reuse the initial blueprint validator, including private size, state identity and native drop restrictions.
            var items = new Table(script); items.Set(1, input);
            var blueprint = NetworkRecipeBlueprint.Parse(script, Row(("schema", DynValue.NewNumber(1)), ("carrier", DynValue.NewString(simulation.Carrier)), ("character", simulation.ConstructionRecipe), ("items", DynValue.NewTable(items))));
            var token = simulation.Record.Inventory.BuildNetworkItem(blueprint.Items.Get(1), simulation.Permit, () =>
            {
                RequireContentMutation(simulation, true);
                if (simulation.Record.Inventory.GeneratedItemCount > 16) throw new InvalidOperationException("Recipe inventory capacity exceeded.");
            });
            simulation.ContentOperation = scheduler.Resolve(token);
            return token;
        }

        private DynValue SetRecipeModel(RecipeSimulation simulation, int index)
        {
            RequireContentMutation(simulation);
            ApplyRecipeModel(simulation, index);
            SampleRecipePresentation(simulation, true);
            return DynValue.True;
        }

        private static void ApplyRecipeModel(RecipeSimulation simulation, int index)
        {
            var record = simulation.Record;
            var manager = record.Entity.Object.GetComponent<ModelManager>();
            if (index == 1 && record.ConstructionModels.Length == 1 && record.ConstructionModels[0] != null && manager == null) return;
            if (index > record.ConstructionModels.Length || record.ConstructionModels[index - 1] == null || manager == null || manager.AvailableModels == null || !manager.AvailableModels.Contains(record.ConstructionModels[index - 1]))
                throw new ArgumentException("Expected a generated native model index.");
            var inventory = record.Entity.Object.GetComponent<InventoryBase>();
            if (manager.ActiveModel != record.ConstructionModels[index - 1] && inventory != null && inventory.GetValidCharacterItems().Count != 0)
                throw new InvalidOperationException("Remove physical equipment before switching a generated model.");
            if (manager.ActiveModel != record.ConstructionModels[index - 1]) manager.ActiveModel = record.ConstructionModels[index - 1];
            if (manager.ActiveModel != record.ConstructionModels[index - 1]) throw new InvalidOperationException("Native model selection did not converge.");
        }
    }
}
