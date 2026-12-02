using System;
using System.IO;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Qualifies portable roster reconstruction, component state, failure cleanup and record migrations.</summary>
    public sealed class CompletionTwoPriorityEightTests
    {
        private string directory;

        [SetUp]
        public void Setup() => directory = Path.Combine(Path.GetTempPath(), "horizen-world-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void Cleanup()
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        [Test]
        public void WorldArchiveReconstructsHierarchyPhysicsAndComponentsAcrossVms()
        {
            Run(@"return {main=function()
                local owner=Resources.createScope('source-world')
                local definition={}
                WorldArchive.registerComponent('game.crate',definition)
                local parent=Entity.create({name='Parent',position=Vector3.new(2,3,4)},owner)
                local child=Entity.create({name='Child',parent=parent,active=false},owner)
                child:setLocalPosition(Vector3.new(1,2,3))
                child:setScale(Vector3.new(2,2,2))
                local token=Entity.attachScript(child,'game.crate',definition,{label='saved'})
                Component.getScriptState(token).count=17
                Component.setScriptEnabled(token,false)
                local body=Entity.create({name='Body'},owner)
                body:addComponent('rigidbody')
                Physics.getBody(body):setMass(3)
                Physics.getBody(body):setGravityEnabled(false)
                Physics.addCollider(body,'box',{size=Vector3.new(2,1,3)})
                local two=Entity.create({name='Body2D'},owner)
                Physics2D.createBody(two,{mass=4,gravityScale=0})
                Physics2D.addCollider(two,'circle',{radius=0.5})
                local request={entities={parent=parent,child=child,body=body,two=two},data={score=42}}
                local archive=WorldArchive.capture(request)
                assert(archive.entities.child.parent=='parent' and archive.entities.body.body.mass==3)
                assert(archive.entities.child.components[1].state.count==17)
                assert(WorldArchive.validate(archive))
                assert(WorldArchive.save('world',request).valid)
                Resources.close(owner)
            end}");
            Run(@"return {main=function()
                assert(#WorldArchive.list()==1)
                local record=WorldArchive.read('world')
                assert(record.schema==1 and record.data.data.score==42)
                assert(not pcall(WorldArchive.restore,record.data))
                WorldArchive.registerComponent('game.crate',{})
                local restored=await(WorldArchive.load('world'))
                assert(restored.data.score==42)
                local child=restored.entities.child
                assert(child:getParent()==restored.entities.parent and not child:isActiveSelf())
                assert(child:getLocalPosition().x==1 and child:getScale().x==2)
                assert(Physics.getBody(restored.entities.body):getMass()==3)
                assert(Physics2D.getBody(restored.entities.two):getMass()==4)
                local component=Component.getScriptState(restored.components.child['game.crate'])
                assert(component.count==17 and component.config.label=='saved' and component.entity==child)
                local copy=WorldArchive.capture({entities=restored.entities,data=restored.data})
                assert(copy.entities.child.components[1].enabled==false)
                restored:close()
                assert(not child:isAlive() and not restored.entities.body:isAlive())
            end}");
        }

        [Test]
        public void FailedRestorePreservesSourceAndReleasesCandidateScope()
        {
            Run(@"return {main=function()
                local source=Entity.create({name='Original'})
                local before=#Entity.getAll()
                local archive=WorldArchive.capture({entities={a=source}})
                local cycle=Data.copy(archive);cycle.entities.a.parent='a'
                assert(not pcall(WorldArchive.restore,cycle))
                local missing=Data.copy(archive);missing.entities.a.parent='missing'
                assert(not pcall(WorldArchive.restore,missing))
                local bad=Data.copy(archive);bad.entities.z=Data.copy(bad.entities.a)
                bad.entities.z.kind='prefab';bad.entities.z.source='missing/prefab';bad.entities.z.colliders=nil
                assert(not pcall(function() await(WorldArchive.restore(bad)) end))
                assert(source:isAlive() and #Entity.getAll()==before)
                local candidate=await(WorldArchive.restore(archive))
                assert(candidate.entities.a~=source and #Entity.getAll()==before+1)
                candidate:close();assert(source:isAlive() and #Entity.getAll()==before)
            end}");
        }

        [Test]
        public void MigrationChainsAreDetachedAndDoNotRewriteRecords()
        {
            Run(@"return {main=function()
                Save.write('progress',{score=4},1)
                local original=Save.read('progress')
                local steps={
                    [1]=function(data,from,to) assert(from==1 and to==2);data.points=data.score;data.score=nil;return data end,
                    [2]=function(data) data.rank='rookie';return data end
                }
                local upgraded=Save.migrate(original,3,steps)
                assert(upgraded.schema==3 and upgraded.data.points==4 and upgraded.data.rank=='rookie')
                assert(original.schema==1 and original.data.score==4 and Save.read('progress').schema==1)
                assert(not pcall(Save.migrate,original,3,{[1]=steps[1]}))
                assert(not pcall(Save.migrate,upgraded,2,{}))
                assert(not pcall(Save.migrate,original,2,{[1]=function() return function() end end}))
                Save.write('progress',upgraded.data,upgraded.schema)
                assert(Save.read('progress').schema==3 and Save.read('progress',true).schema==1)
            end}");
        }

        private void Run(string source)
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider(), directory);
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
            for (var i = 0; i < 150 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
