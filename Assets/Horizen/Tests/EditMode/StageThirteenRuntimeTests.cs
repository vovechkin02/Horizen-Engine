using System;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Networking.Scripting;
using MoonSharp.Interpreter;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Tests transport-independent wire data limits and offline endpoint registration.</summary>
    public sealed class StageThirteenRuntimeTests
    {
        [Test]
        public void WireCodec_CopiesNestedValuesAndRejectsUnsafeData()
        {
            var script = new Script();
            var data = script.DoString("return {score=42, enabled=true, label='hello', nested={1,2,3}}");
            var copy = NetworkWireCodec.Copy(script, data);
            Assert.That(copy.Table.Get("score").Number, Is.EqualTo(42));
            Assert.That(copy.Table.Get("nested").Table.Get(2).Number, Is.EqualTo(2));
            copy.Table.Get("nested").Table.Set(2, DynValue.NewNumber(100));
            Assert.That(data.Table.Get("nested").Table.Get(2).Number, Is.EqualTo(2));
            Assert.Throws<ArgumentException>(() => NetworkWireCodec.Copy(script, script.DoString("local t={}; t.self=t; return t")));
            Assert.Throws<ArgumentException>(() => NetworkWireCodec.Copy(script, DynValue.NewNumber(double.NaN)));
            Assert.Throws<ArgumentException>(() => NetworkWireCodec.Copy(script, DynValue.NewString(new string('x', 2049))));
            Assert.Throws<ArgumentException>(() => NetworkWireCodec.Copy(script, script.DoString("return {callback=function() end}")));
            Assert.Throws<ArgumentException>(() => NetworkWireCodec.Copy(script, script.DoString("return setmetatable({}, {})")));
        }

        [Test]
        public void Endpoints_ValidateSchemasAndRejectOfflineRequests()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local rpc=Network.RPC
                assert(rpc.register('echo',{direction='server',parameters={text='string'},result='string',handler=function(ctx,data) return data.text end}))
                assert(not pcall(rpc.register,'echo',{direction='server'}))
                assert(not pcall(rpc.register,'invalid',{direction='both'}))
                assert(not pcall(rpc.register,'invalid',{direction='server',parameters={x='System.Type'}}))
                assert(not pcall(rpc.register,'invalid',{direction='server',permission='owner',ownerParameter='x',parameters={x='string'}}))
                assert(not pcall(rpc.register,'invalid',{direction='server',handler=true}))
                assert(not pcall(rpc.callServer,'echo',{text='hello'}))
                assert(not pcall(Network.awaitReady))
                assert(not Network.isReady())
                assert(not pcall(Network.Variables.create,{name='score',type='integer',value=1}))
                assert(Network.Variables.get('score')==nil and #Network.Variables.getAll()==0)
                assert(rpc.unregister('echo') and not rpc.unregister('echo'))
                assert(Network.Messages.register('notice',{direction='client',parameters={text='string'}}))
                assert(Network.Messages.unregister('notice'))
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void Manifest_AcceptsStageTwelve()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.12.0")));
        }
    }
}
