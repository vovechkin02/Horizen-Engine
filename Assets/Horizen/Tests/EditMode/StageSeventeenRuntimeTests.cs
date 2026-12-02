using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks custom schemas, registration lifetimes and portable graph definitions.</summary>
    public sealed class StageSeventeenRuntimeTests
    {
        [Test]
        public void CustomNodes_ValidateAndSerializeWithoutRunningLua()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('custom-nodes')
                local called=false
                local function run() called=true; return true end
                assert(Behavior.registerAction('Lua/Count',{args={amount='integer'},run=run},owner))
                assert(Behavior.registerCondition('Lua/Ready',{run=run},owner))
                assert(Behavior.registerModifier('Lua/Guard',{run=run},owner))
                assert(Behavior.registerComposite('Lua/Choose',{run=run},owner))
                assert(Behavior.registerEvent('Lua/Event',{run=run},owner))
                assert(Behavior.describeTask('Lua/Count').args.amount=='integer')
                local def={root={type='Lua/Choose',children={{type='Lua/Guard',child={type='Lua/Count',args={amount=2}}},{type='subgraph',root={type='Lua/Ready'}},{type='Lua/Event',event='ready'}}}}
                assert(Behavior.validate(def))
                local saved=Behavior.serialize(def)
                local graph=Behavior.compile(Behavior.deserialize(saved))
                assert(graph.nodeCount==6 and not called)
                Behavior.release(graph)
                assert(not pcall(Behavior.registerAction,'Lua/Count',{run=run}))
                assert(not pcall(Behavior.registerAction,'system',{run=run}))
                assert(not pcall(Behavior.compile,{root={type='Lua/Count',args={amount=2.5}}}))
                assert(not pcall(Behavior.compile,{root={type='Lua/Guard'}}))
                assert(not pcall(Behavior.deserialize,'invalid'))
                assert(not pcall(Behavior.serialize,{root={type='success'},callback=run}))
                Resources.close(owner)
                assert(not pcall(Behavior.compile,def))
                assert(not Behavior.unregister('Lua/Count'))
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
