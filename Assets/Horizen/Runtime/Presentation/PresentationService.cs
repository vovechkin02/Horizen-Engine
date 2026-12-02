using System;
using Horizen.Assets;
using Horizen.Core;
using Horizen.Entities;
using Horizen.Lifetimes;
using Horizen.Presentation.Audio;
using Horizen.Presentation.Graphics;
using Horizen.Presentation.UI;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;

namespace Horizen.Presentation
{
    /// <summary>Coordinates local presentation APIs with the game VM lifecycle.</summary>
    internal sealed class PresentationService : IDisposable
    {
        private readonly UiService ui;
        private readonly AudioService audio;
        private readonly GraphicsService graphics;
        private readonly PlatformService platform;
        internal PresentationService(Script script, AssetService assets, EntityService entities, LuaScheduler scheduler, IGameLog log, Func<CallbackArguments, int, ResourceScope> scope)
        {
            var resources = new PresentationResources(script, assets, scheduler, scope);
            ui = new UiService(resources, log);
            audio = new AudioService(resources, entities);
            graphics = new GraphicsService(resources, entities);
            platform = new PlatformService(resources);
            try { ui.Register(); audio.Register(); graphics.Register(); platform.Register(); }
            catch (Exception registrationFailure)
            {
                try { Dispose(); }
                catch (Exception cleanupFailure) { throw new AggregateException("Presentation registration and cleanup failed.", registrationFailure, cleanupFailure); }
                throw;
            }
        }
        internal bool SetBehaviorMaterial(EntityRecord entity, UnityEngine.Renderer renderer, int slot, AssetLease lease) => graphics.SetBehaviorMaterial(entity, renderer, slot, lease);
        internal void SetBehaviorTimeScale(float scale) => platform.SetTimeScale(scale);
        internal void Poll() { platform.Poll(); ui.Poll(); audio.Poll(); graphics.Poll(); }
        public void Dispose()
        {
            try { ui.Dispose(); }
            finally
            {
                try { audio.Dispose(); }
                finally { try { graphics.Dispose(); } finally { platform.Dispose(); } }
            }
        }
    }
}
