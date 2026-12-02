using System;
using Horizen.Characters;
using Horizen.Lifetimes;

namespace Horizen.Networking.Characters
{
    /// <summary>Limits online recipe construction to one engine-owned local simulation and one live server session.</summary>
    internal sealed class ServerRecipePermit
    {
        private readonly ResourceScope owner;
        private readonly Func<bool> valid;
        private CharacterService.Record record;

        internal ServerRecipePermit(ResourceScope owner, Func<bool> valid)
        {
            this.owner = owner;
            this.valid = valid;
        }

        internal void Require(ResourceScope scope)
        {
            if (owner.IsDisposed || !valid() || !scope.IsWithin(owner))
                throw new InvalidOperationException("Server recipe construction authority has ended.");
            ExecutionPolicy.RequireOwnership(scope);
        }

        internal void Bind(CharacterService.Record value)
        {
            Require(value.Entity.Scope);
            if (record != null || !value.Entity.Owned || value.Entity.NetworkBound || !NetworkAuthority.IsRecipeSimulation(value.Entity.Object))
                throw new InvalidOperationException("Expected a single newly constructed local simulation.");
            NetworkAuthority.RequireNativeLocalHierarchy(value.Entity.Object);
            record = value;
        }

        internal void Require(CharacterService.Record value)
        {
            Require(value.Entity.Scope);
            if (record != value || !value.Alive || !value.Entity.Owned || value.Entity.NetworkBound || !NetworkAuthority.IsRecipeSimulation(value.Entity.Object))
                throw new InvalidOperationException("Recipe authority is limited to its own live local simulation.");
            NetworkAuthority.RequireNativeLocalHierarchy(value.Entity.Object);
        }
    }
}
