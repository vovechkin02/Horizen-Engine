using System.Linq;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates archive compatibility, native geometry and stable joint reconstruction.</summary>
    public sealed class CompletionThreePriorityEightTests
    {
        [Test]
        public void NativeComponentsAndJointEndpointsRoundTrip()
        {
            Run(@"return {main=function()
                local owner=Resources.createScope('native-world')
                local a=Entity.create({name='Joint source'},owner);a:addComponent('rigidbody')
                local b=Entity.create({name='Joint endpoint'},owner);b:addComponent('rigidbody')
                local light=a:addComponent('light');light:setProperty('intensity',2)
                local joint=Physics.createJoint(a,'configurable',{connected=b})
                joint:configureAxes({x='Limited',angularX='Limited'})
                joint:configureLimits({linear={limit=2},lowX={limit=-20},highX={limit=30}})
                local shape=Physics.addCollider(a,'box',{size=Vector3.new(1,2,3)})
                shape:setMaterial({staticFriction=0.3,dynamicFriction=0.2,bounciness=0.4})
                local mesh=Physics.addMeshCollider(b,{vertices={{x=0,y=0,z=0},{x=1,y=0,z=0},{x=0,y=1,z=0},{x=0,y=0,z=1}},triangles={1,3,2,1,2,4,1,4,3,2,3,4}})
                local two=Entity.create({name='Polygon'},owner);Physics2D.createBody(two,{gravityScale=0})
                Physics2D.addCollider(two,'polygon',{points={{x=0,y=0},{x=1,y=0},{x=0,y=1}}})
                local snapshot=WorldArchive.capture({entities={a=a,b=b,two=two},liveState=true})
                assert(snapshot.schema==2 and snapshot.entities.a.joints[1].connected=='b')
                local invalid=Data.copy(snapshot);invalid.entities.a.joints[1].connected='missing'
                assert(not pcall(WorldArchive.validate,invalid))
                invalid=Data.copy(snapshot);invalid.entities.a.joints[1].configuration.lowX.limit=60
                assert(not pcall(WorldArchive.validate,invalid))
                invalid=Data.copy(snapshot);invalid.entities.b.colliders[1].triangles[1]=99
                assert(not pcall(WorldArchive.validate,invalid))
                local world=await(WorldArchive.restore(snapshot))
                local next=WorldArchive.capture({entities=world.entities,liveState=true})
                assert(next.entities.a.native[1].lights[1].intensity==2)
                assert(next.entities.a.joints[1].connected=='b' and next.entities.a.joints[1].configuration.linear.limit==2)
                assert(math.abs(next.entities.a.colliders[1].material.bounce-0.4)<0.001)
                assert(next.entities.b.colliders[1].kind=='mesh' and #next.entities.two.colliders[1].points==3)
                world:close();assert(a:isAlive() and b:isAlive());Resources.close(owner)
            end}");
        }

        [Test]
        public void SceneManifestRejectsCrossSceneParentAndDuplicateSources()
        {
            Run(@"return {main=function()
                local a=Entity.create({});local b=Entity.create({parent=a})
                local snapshot=WorldArchive.capture({entities={a=a,b=b},multiScene=true})
                local key=snapshot.activeScene
                local invalid=Data.copy(snapshot);invalid.scenes.other=Data.copy(invalid.scenes[key])
                assert(not pcall(WorldArchive.validate,invalid))
                invalid.scenes.other.scene='Other scene';invalid.scenes.other.address=nil
                invalid.entities.b.sceneKey='other';assert(not pcall(WorldArchive.validate,invalid))
                invalid=Data.copy(snapshot);invalid.activeScene='missing';assert(not pcall(WorldArchive.validate,invalid))
                invalid=Data.copy(snapshot);invalid.entities.b.sceneKey='missing';assert(not pcall(WorldArchive.validate,invalid))
                local legacy=WorldArchive.capture({entities={a=a,b=b}})
                assert(legacy.schema==1 and WorldArchive.validate(legacy))
                legacy.entities.a.native=nil;legacy.entities.a.joints=nil;legacy.entities.b.native=nil;legacy.entities.b.joints=nil
                local world=await(WorldArchive.restore(legacy));assert(world.entities.b:getParent()==world.entities.a);world:close()
            end}");
        }

        private static void Run(string source)
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup(); game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
            for (var i = 0; i < 200 && game.State == GameState.Starting; i++) game.Tick(0.02, 0.02);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
