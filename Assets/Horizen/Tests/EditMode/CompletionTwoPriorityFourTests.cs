using System.Reflection;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Lifetimes;
using Horizen.Scripting;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates the new possession schema, offline rejection, and lifecycle permission registration.</summary>
    public sealed class CompletionTwoPriorityFourTests
    {
        [Test]
        public void ControlPolicyRejectsUnknownFieldsDuplicatesAndOutOfRangeValues()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(Network.Control.validatePolicy({look=true,aim=true,requireIdentity=true,
                    combat={{slot=0,action=0}},abilities={1,2},equipment={{id=7001,group=0}},collectRadius=2,collectMask=-1}))
                assert(Network.Control.validatePolicy({}))
                local invalid={
                    {teleport=true}, {look='yes'}, {combat={{slot=-1,action=0}}},
                    {combat={{slot=0,action=0},{slot=0,action=0}}}, {abilities={0}}, {abilities={1,1}},
                    {equipment={{id=1.5,group=0}}}, {equipment={{id=4294967296,group=0}}},
                    {collectRadius=6}, {collectMask=0.5}, {combat={[1]={slot=0,action=0},[3]={slot=0,action=1}}}
                }
                for _,options in ipairs(invalid) do assert(not pcall(Network.Control.validatePolicy,options)) end
                assert(not pcall(Network.Control.input,{horizontal=2,forward=0}))
                assert(not pcall(Network.Control.input,{horizontal=0,forward=0,look={x=0,y=0,z=0}}))
                assert(not pcall(Network.Control.input,{horizontal=0,forward=0,aim='yes'}))
                assert(not pcall(Network.Control.input,{horizontal=0,forward=0,use={slot=0,action=0,active=true,damage=999}}))
                assert(not pcall(Network.Control.input,{horizontal=0,forward=0,look={x=0,y=0,z=1}}))
                assert(not pcall(Network.Control.request,'reload',{slot=0,action=0}))
                assert(not Network.Control.getLocalStatus().assigned and Network.Control.getLocalState()==nil)
                assert(Network.Control.getLocalView()==nil)
                assert(not Network.Admission.getStatus().cloudGate)
                assert(not pcall(Network.Admission.issue,'player',60))
                assert(not pcall(Network.Admission.getIdentity,'0'))
                assert(Diagnostics.getApiContracts('Network')['Control.assign'].maxArgs==3)
                assert(Diagnostics.getApiContracts('Network')['Admission.issue'].permission=='globalLifecycle')
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void RestrictedCallbacksCannotIssueTicketsOrChangeCameraAttachment()
        {
            using var root = new ResourceScope("game");
            using var runtime = new LuaRuntime(GameManifest.Parse(GameManifestTests.ValidJson), new RecordingGameLog(), _ => { }, root, new FakeAssetProvider());
            using var invocation = root.CreateChild("invocation");
            typeof(ResourceScope).GetProperty("RestrictScopeAccess", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(invocation, true);
            var function = runtime.Execute(@"return function()
                local function denied(fn,...)
                    local ok,err=pcall(fn,...)
                    assert(not ok and tostring(err):find('Global lifecycle permission required',1,true))
                end
                denied(Network.Admission.issue,'player',60)
                denied(Network.Admission.configureCloud)
                denied(Network.Admission.setCloudTicket,'qualification-ticket-0123456789')
                denied(Network.Admission.revokeIdentity,'player')
                denied(Network.Control.detachCamera)
                return true
            end", "restricted");
            var result = runtime.Scheduler.Start(function, invocation, true);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Result.Boolean, Is.True);
        }

        [Test]
        public void PreviousManifestIsAccepted()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.13")));
        }
    }
}
