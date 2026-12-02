using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks new compiler schemas, graph identity and typed guard validation.</summary>
    public sealed class PrioritySixRuntimeTests
    {
        [Test]
        public void GraphExtensions_ValidateSchemasAndStableDefinitionIdentity()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('priority6-edit')
                local def={blackboard={score={type='integer',value=0},ready={type='boolean',value=false}},root={type='reactiveSelector',abort='both',guards={{var='ready'},true},children={{type='success'},{type='waitFrames',frames=20}}}}
                local first=Behavior.compile(def,owner)
                local second=Behavior.compile(Data.copy(def),owner)
                local info=Behavior.getGraphInfo(first)
                assert(info.checkpointKey==Behavior.getGraphInfo(second).checkpointKey)
                assert(info.blackboard.score=='integer' and not info.offlineOnly and not info.authored)
                assert(not pcall(Behavior.compile,{root={type='reactiveSelector',guards={true},children={{type='success'},{type='failure'}}}}))
                assert(not pcall(Behavior.compile,{root={type='reactiveSelector',abort='unknown',guards={true},children={{type='success'}}}}))
                assert(not pcall(Behavior.compile,{root={type='reactiveSelector',guards={3},children={{type='success'}}}}))
                local native=Behavior.compile({blackboard={score={type='integer',value=0}},root={type='nativeSubgraph',id='slot',bindings={score='score'}}},owner)
                assert(Behavior.getGraphInfo(native).offlineOnly)
                assert(not pcall(Behavior.compile,{root={type='nativeSubgraph',bindings={Self='Self'}}}))
                assert(not pcall(Behavior.compile,{root={type='nativeSubgraph',bindings={value='missing'}}}))
                Resources.close(owner)
                assert(not pcall(Behavior.getGraphInfo,first))
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
