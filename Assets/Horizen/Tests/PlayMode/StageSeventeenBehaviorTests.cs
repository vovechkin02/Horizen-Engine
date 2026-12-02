using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises native custom nodes, isolated yielding callbacks and cancellation.</summary>
    public sealed class StageSeventeenBehaviorTests
    {
        [UnityTest]
        public IEnumerator LuaNodes_IndependentStateAndCancellation()
        {
            yield return Run(@"return {main=function()
                local owner=Resources.createScope('lua-graph-test')
                Behavior.registerAction('Lua/Add',{args={value='integer'},run=function(ctx,args)
                    ctx.state.count=(ctx.state.count or 0)+1
                    await(Time.nextFrame())
                    ctx:set('score',ctx:get('score')+args.value)
                    return ctx.state.count==2 and 'success' or 'running'
                end},owner)
                Behavior.registerCondition('Lua/Check',{run=function(ctx) return ctx:get('score')>=4 end},owner)
                Behavior.registerModifier('Lua/Guard',{run=function() return true end},owner)
                Behavior.registerComposite('Lua/Choose',{run=function(ctx)
                    if ctx.previousChild==0 then return 1 end
                    if ctx.previousStatus~='Success' then return 'failure' end
                    if ctx.previousChild<ctx.childCount then return ctx.previousChild+1 end
                    return 'success'
                end},owner)
                Behavior.registerEvent('Lua/Listen',{run=function(ctx) ctx:set('message',ctx.signal);return true end},owner)
                Behavior.registerAction('Lua/Wait',{run=function(ctx) await(Time.waitRealtime(2));ctx:set('score',999);return true end},owner)
                local def={blackboard={score={type='integer',value=0},message={type='string',value=''}},root={type='Lua/Choose',children={
                    {type='Lua/Guard',child={type='Lua/Add',args={value=2}}}, {type='Lua/Check'}, {type='Lua/Listen',event='ready'}
                }}}
                local graph=Behavior.compile(Behavior.deserialize(Behavior.serialize(def)),owner)
                local a=Entity.create({name='custom-a'},owner);local b=Entity.create({name='custom-b'},owner)
                local first=Behavior.attach(a,graph,nil,owner);local second=Behavior.attach(b,graph,{blackboard={score=10}},owner)
                assert(first:getAuthority()=='offline')
                first:signal('ready','a');second:signal('ready','b')
                for i=1,240 do if first:getStatus()=='Success' and second:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(first:getStatus()=='Success' and second:getStatus()=='Success')
                assert(first:get('score')==4 and second:get('score')==14 and first:get('message')=='a' and second:get('message')=='b')
                assert(not pcall(function() first:publish('score','score') end))
                local c=Entity.create({name='custom-c'},owner)
                local slow=Behavior.compile({blackboard={score={type='integer',value=0}},root={type='Lua/Wait'}},owner)
                local pending=Behavior.attach(c,slow,nil,owner)
                await(Time.nextFrame());pending:stop();await(Time.nextFrame())
                assert(pending:get('score')==0)
                Resources.close(owner);assert(not first:isAlive() and not second:isAlive() and not pending:isAlive())
                Log.info('stage17 complete')
            end}");
        }

        [UnityTest, Explicit("Requires a prepared UCC/GreedyVox server-owned NPC Addressable at network/prefabs/stage12-character.")]
        public IEnumerator ServerNpc_UsesPrivateGraphAndExplicitPublication()
        {
            yield return Run(@"return {main=function()
                await(Network.registerPrefab('npc','network/prefabs/stage12-character'))
                await(Network.startHost({port=18787,timeout=15}))
                await(Network.awaitReady())
                local npc=Network.Characters.spawn('npc',{position=Vector3.new(0,1,0)})
                for i=1,120 do if Behavior.canAttach(npc) then break end await(Time.nextFrame()) end
                assert(Behavior.canAttach(npc))
                Behavior.registerAction('Lua/Server',{run=function(ctx) assert(ctx.server);ctx:set('score',7);return true end})
                local graph=Behavior.compile({blackboard={score={type='integer',value=0}},root={type='sequence',children={{type='UCC/IsAlive'},{type='Lua/Server'}}}})
                local ai=Behavior.attach(npc,graph)
                for i=1,120 do if ai:getStatus()=='Success' then break end await(Time.nextFrame()) end
                assert(ai:getAuthority()=='server' and ai:get('score')==7 and ai:getStatus()=='Success')
                assert(not Network.Variables.exists('aiScore'))
                Network.Variables.create({name='aiScore',type='integer',value=0})
                assert(ai:publish('score','aiScore')==7)
                assert(Network.Variables.get('aiScore')==7)
                Network.despawn(npc);await(Time.nextFrame());assert(not ai:isAlive())
                assert(await(Network.stop()))
                Log.info('stage17 complete')
            end}");
        }

        private static IEnumerator Run(string source)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), source, "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 50;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage17 complete"));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Entries.Add(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
