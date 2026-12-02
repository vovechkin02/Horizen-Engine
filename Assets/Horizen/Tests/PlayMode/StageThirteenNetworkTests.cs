using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises the actual NGO host session and queued local transport without cloud services.</summary>
    public sealed class StageThirteenNetworkTests
    {
        [UnityTest]
        public IEnumerator Host_RpcVariablesMessagesAndRoles()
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
            game.Start(GameManifest.Load(), @"local Game={}
                local starts,stops,roleJobs,received=0,0,0,0
                function Game.onServerStarted(ctx) assert(ctx.role=='server' and ctx.host); starts=starts+1 end
                function Game.onClientStarted(ctx) assert(ctx.role=='client' and ctx.host); starts=starts+1 end
                function Game.onServerStopped() stops=stops+1 end
                function Game.onClientStopped() stops=stops+1 end
                function Game.serverMain() await(Time.nextFrame()); roleJobs=roleJobs+1 end
                function Game.clientMain() await(Time.nextFrame()); roleJobs=roleJobs+1 end
                function Game.main()
                    Network.RPC.register('sum',{direction='server',parameters={a='integer',b='integer'},result='integer',handler=function(ctx,data)
                        assert(ctx.sender=='0' and ctx.isServerSender); await(Time.nextFrame()); return data.a+data.b
                    end})
                    Network.RPC.register('echo',{direction='client',parameters={text='string'},result='string',handler=function(ctx,data) return data.text end})
                    Network.RPC.register('bad',{direction='server',result='number',handler=function() error('private stack trace') end})
                    Network.RPC.register('busy',{direction='server',result='nil',handler=function() while true do end end})
                    Network.RPC.register('slow',{direction='server',result='nil',handler=function() await(Time.waitRealtime(5)) end})
                    Network.RPC.register('owner',{direction='server',permission='owner',ownerParameter='object',parameters={object='networkObject'},result='boolean',handler=function(ctx,data) return ctx:owns(data.object) end})
                    Network.Messages.register('notice',{direction='client',parameters={text='string'},handler=function(ctx,data) assert(ctx.sender=='0' and data.text=='hello'); received=received+1 end})
                    await(Network.registerPrefab('sample','network/prefabs/sample'))
                    await(Network.startHost({port=18783,timeout=10})); assert(await(Network.awaitReady()))
                    assert(await(Network.RPC.callServer('sum',{a=2,b=5}))==7)
                    assert(starts==2 and roleJobs==2)
                    assert(await(Network.RPC.callClient('0','echo',{text='ok'}))=='ok')
                    assert(not pcall(Network.RPC.callServer,'sum',{a=1,b=2,extra=3}))
                    assert(not pcall(Network.RPC.callServer,'sum',{a=1.5,b=2}))
                    assert(not pcall(function() await(Network.RPC.callServer('bad',{})) end))
                    assert(not pcall(function() await(Network.RPC.callServer('busy',{})) end))
                    assert(await(Network.RPC.callServer('sum',{a=1,b=1}))==2)
                    assert(not pcall(function() await(Network.RPC.callServer('slow',{},0.1)) end))
                    local object=Network.spawn('sample')
                    assert(await(Network.RPC.callServer('owner',{object=object})))
                    assert(not pcall(Network.RPC.callServer,'owner',{object={}}))
                    local variable=Network.Variables.create({name='score',type='integer',value=0})
                    assert(variable.value==0 and Network.Variables.set('score',42)==42)
                    assert(not pcall(Network.Variables.set,'score',0.5))
                    Network.Variables.create({name='private',type='table',value={count=1},readPermission='owner',owner='0'})
                    local value=Network.Variables.get('private'); value.count=99
                    assert(Network.Variables.get('private').count==1)
                    assert(not pcall(Network.Variables.create,{name='bad',type='number',value=1,writePermission='owner'}))
                    assert(Network.Messages.broadcast('notice',{text='hello'})==1)
                    for i=1,10 do if received==1 then break end; await(Time.nextFrame()) end
                    assert(received==1)
                    assert(Network.Variables.remove('score') and not Network.Variables.exists('score'))
                    Network.despawn(object)
                    assert(await(Network.stop())); await(Time.nextFrame())
                    assert(stops==2 and not Network.isReady() and #Network.Variables.getAll()==0)
                    Log.info('stage13 host complete')
                end
                return Game", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 40;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("stage13 host complete"));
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
