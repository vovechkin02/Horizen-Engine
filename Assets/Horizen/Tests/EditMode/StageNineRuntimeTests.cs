using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Horizen.Tests
{
    /// <summary>Qualifies pure Lua registration, ordinary cameras, physics queries and independent input assets.</summary>
    public sealed class StageNineRuntimeTests
    {
        [Test]
        public void StageNine_CameraPhysicsAndInputScopes()
        {
            var log = new RecordingGameLog();
            var provider = new FakeAssetProvider();
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = new InputActionMap("Gameplay");
            map.AddAction("Jump", InputActionType.Button, "<Keyboard>/space");
            asset.AddActionMap(map);
            provider.Content["input/test"] = asset;
            try
            {
                using var game = new GameApplication(log, provider);
                game.BeginStartup();
                game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                    local scope=Resources.createScope('stage9')
                    local a=Camera.create({name='camera-one',fieldOfView=55},scope)
                    local b=Camera.create({name='camera-two',active=false},scope)
                    assert(Camera.getActive()==a and a.camera:getFieldOfView()==55)
                    b.camera:activate(); assert(Camera.getActive()==b)
                    assert(#Camera.getAll()==2)
                    assert(not pcall(function() a.camera:setFieldOfView(200) end))
                    assert(not pcall(function() a.camera:setClipPlanes(10,1) end))
                    assert(not pcall(function() Camera.setActive({id=a.id}) end))
                    assert(not pcall(function() a.camera.getFieldOfView(b.camera) end))
                    local p=Entity.create({position=Vector3.new(200,200,200)},scope)
                    p:addComponent('boxCollider')
                    Physics.syncTransforms()
                    local hit=Physics.raycast(Vector3.new(200,200,195),Vector3.new(0,0,1),10)
                    assert(hit and hit.entity==p and math.abs(hit.distance-4.5)<0.01)
                    local hits=Physics.raycastAll(Vector3.new(200,200,195),Vector3.new(0,0,1),10)
                    assert(#hits>=1 and hits[1].entity==p)
                    assert(Physics.checkSphere(Vector3.new(200,200,200),1))
                    assert(not pcall(Physics.raycast,Vector3.zero(),Vector3.zero(),10))
                    assert(not pcall(Physics.overlapSphere,Vector3.zero(),-1))
                    local body=p:addComponent('rigidbody')
                    local rb=Physics.getBody(p)
                    rb:setMass(3); assert(rb:getMass()==3)
                    rb:setKinematic(true)
                    assert(not pcall(function() rb:addForce(Vector3.new(1,0,0)) end))
                    assert(Animation.forEntity(p)==nil)
                    local first=await(Input.load('input/test',scope))
                    local second=await(Input.load('input/test',scope))
                    first:setBinding('Gameplay/Jump',0,'<Keyboard>/j')
                    assert(first:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/j')
                    assert(second:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/space')
                    local json=first:exportBindings()
                    first:resetBindings()
                    first:importBindings(json)
                    assert(first:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/j')
                    assert(not pcall(function() first:setBinding('Gameplay/Jump',4,'<Keyboard>/k') end))
                    assert(not pcall(function() first:read('unknown') end))
                    first:close(); assert(not first:isAlive() and second:isAlive())
                    Resources.close(scope)
                    assert(not a:isAlive() and not second:isAlive())
                    assert(not pcall(function() rb:getMass() end))
                    assert(Camera.getActive()==nil)
                end}", "Test", true);
                for (var i = 0; i < 40 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                Assert.That(provider.Releases, Is.EqualTo(2));
                Assert.That(asset.FindAction("Gameplay/Jump").bindings[0].overridePath, Is.Null);
            }
            finally { Object.DestroyImmediate(asset); }
        }
    }
}
