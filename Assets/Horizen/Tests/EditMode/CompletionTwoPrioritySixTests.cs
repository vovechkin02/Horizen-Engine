using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates nested guard schemas and selectable native subgraphs before attachment.</summary>
    public sealed class CompletionTwoPrioritySixTests
    {
        [Test]
        public void CompilerValidatesComposableGuardsAndSubgraphSelection()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('completion2-priority6')
                local def={blackboard={ready={type='boolean',value=false},score={type='integer',value=1}},root={type='reactiveSelector',guards={{all={{var='ready'},{any={{variable='score',operator='ge',value=1},{['not']=false}}}}},true},children={{type='success'},{type='failure'}}}}
                assert(Behavior.validate(def))
                local graph=Behavior.compile(def,owner)
                assert(not Behavior.getGraphInfo(graph).offlineOnly)
                assert(Behavior.describeTask('reactiveSelector').fields.guards.type=='guardExpressionList')
                assert(Behavior.describeTask('switchSubgraph').fields.selection.required)
                local choices={type='switchSubgraph',selection=1,children={{type='success'},{type='failure'}}}
                assert(Behavior.validate({root=choices}))
                choices.selection=true;assert(not pcall(Behavior.validate,{root=choices}))
                def.root.guards[1]={all={}};assert(not pcall(Behavior.validate,def))
                def.root.guards[1]={variable='ready',operator='gt',value=false};assert(not pcall(Behavior.validate,def))
                def.root.guards[1]={all={true},any={false}};assert(not pcall(Behavior.validate,def))
                def.root.guards[1]={variable='score',operator='eq',value='wrong'};assert(not pcall(Behavior.validate,def))
                local cycle={};cycle['not']=cycle;def.root.guards[1]=cycle;assert(not pcall(Behavior.validate,def))
                assert(Behavior.describeTask('Movement/HoldGeometryCover').args.duration=='number')
                Resources.close(owner)
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
