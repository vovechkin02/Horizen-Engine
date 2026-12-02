using System;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates opt-in deployment configuration and native legacy migration contracts.</summary>
    public sealed class CompletionTwoPriorityTenTests
    {
        [Test]
        public void DeploymentDefaultsAndLaunchOptionsAreBounded()
        {
            var manifest = GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.19"));
            Assert.That(manifest.deployment.networkPolicy, Is.EqualTo("development"));
            manifest.deployment.networkPolicy = "recipeDirect";
            Assert.DoesNotThrow(manifest.Validate);
            manifest.deployment.networkPolicy = "invalid";
            Assert.Throws<ArgumentException>(manifest.Validate);
            var options = DeploymentLaunchOptions.Parse(new[] { "player", "-batchmode", "-horizenRole", "server", "-horizenPort", "18820", "-horizenListenAddress", "0.0.0.0" });
            Assert.That(options.Role, Is.EqualTo("server"));
            Assert.That(options.Port, Is.EqualTo(18820));
            Assert.That(options.ListenAddress, Is.EqualTo("0.0.0.0"));
            Assert.That(options.Address, Is.EqualTo("127.0.0.1"));
            Assert.Throws<ArgumentException>(() => DeploymentLaunchOptions.Parse(new[] { "-horizenPort", "0" }));
            Assert.Throws<ArgumentException>(() => DeploymentLaunchOptions.Parse(new[] { "-horizenRole", "server", "-horizenRole", "client" }));
            Assert.Throws<ArgumentException>(() => DeploymentLaunchOptions.Parse(new[] { "-horizenAddress", "-batchmode" }));
        }

        [Test]
        public void MigrationPreservesExplicitFieldsAndRejectsUnknownTasksAndAborts()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local source={schema=1,blackboard={ready={type='boolean',value=false}},root={task='Composites/Selector',abort='both',guards={{var='ready'},true},children={{task='Actions/Wait',id='fast',fields={seconds=0.1}},{task='MyGame.LegacyIdle'}}}}
                assert(not pcall(Behavior.migrateLegacy,source))
                local migrated=Behavior.migrateLegacy(source,{['MyGame.LegacyIdle']='Actions/Idle'})
                assert(migrated.nodeCount==3 and migrated.definition.root.type=='reactiveSelector')
                assert(migrated.definition.root.children[1].type=='wait' and migrated.definition.root.children[1].seconds==0.1)
                assert(migrated.mappedNodes['1.2'].target=='Actions/Idle' and #migrated.warnings==1)
                assert(Behavior.validate(migrated.definition))
                assert(source.root.task=='Composites/Selector' and source.root.type==nil)
                source.root.guards=nil;assert(not pcall(Behavior.migrateLegacy,source,{['MyGame.LegacyIdle']='Actions/Idle'}))
                source.root.abort='none';source.root.children[1].fields={seconds='wrong'}
                assert(not pcall(Behavior.migrateLegacy,source,{['MyGame.LegacyIdle']='Actions/Idle'}))
                assert(Network.getDeploymentPolicy()=='development')
                assert(type(Deployment.getLaunchOptions().port)=='number')
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void HeadlessManifestRejectsGraphicalStartupBeforeGameCode()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            var manifest = GameManifest.Parse(GameManifestTests.ValidJson);
            manifest.deployment.requireHeadless = true;
            game.BeginStartup();
            game.Start(manifest, "return {main=function() error('should not run') end}", "Test", false);
            Assert.That(game.State, Is.EqualTo(GameState.Faulted));
        }
    }
}
