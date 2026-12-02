using System;
using System.IO;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Horizen.Tests
{
    /// <summary>Checks persistent profiles, isolated action layouts, camera validation, and local native physics construction.</summary>
    public sealed class PrioritySevenRuntimeTests
    {
        [Test]
        public void InputProfilesAndPhysics_ValidateAndRestore()
        {
            var directory = Path.Combine(Path.GetTempPath(), "horizen-p7-" + Guid.NewGuid().ToString("N"));
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = new InputActionMap("Gameplay");
            map.AddAction("Jump", InputActionType.Button, "<Keyboard>/space");
            map.AddAction("Move", InputActionType.Value);
            asset.AddActionMap(map);
            try
            {
                for (var pass = 0; pass < 2; pass++)
                {
                    var provider = new FakeAssetProvider(); provider.Content["input/test"] = asset;
                    var log = new RecordingGameLog();
                    using var game = new GameApplication(log, provider, directory);
                    game.BeginStartup();
                    var profile = pass == 0 ? "first:setBinding('Gameplay/Jump',0,'<Keyboard>/j'); first:saveProfile('player')" : "first:loadProfile('player'); assert(first:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/j')";
                    game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                        local owner=Resources.createScope('priority7')
                        local first=await(Input.load('input/test',owner))
                        local second=await(Input.load('input/test',owner))
                        " + profile + @"
                        assert(second:getBindings('Gameplay/Jump')[1].effectivePath=='<Keyboard>/space')
                        assert(#Input.listProfiles()==1)
                        second:addComposite('Gameplay/Move','2DVector',{up='<Keyboard>/w',down='<Keyboard>/s',left='<Keyboard>/a',right='<Keyboard>/d'})
                        assert(#second:getBindings('Gameplay/Move')==5)
                        assert(not pcall(function() second:loadProfile('player') end))
                        assert(not pcall(function() first:addComposite('Gameplay/Move','2DVector',{up='<Keyboard>/w'}) end))
                        local camera=Camera.create({active=false},owner)
                        camera.camera:configureView({viewport={x=0,y=0,width=0.5,height=1},depth=2})
                        assert(not pcall(function() camera.camera:configureView({viewport={x=0.8,y=0,width=0.5,height=1}}) end))
                        local a=Entity.create({name='2d-a',position=Vector3.new(321,321,0)},owner)
                        local b=Entity.create({name='2d-b',position=Vector3.new(323,321,0)},owner)
                        local body=Physics2D.createBody(a,{type='Dynamic',mass=2,gravityScale=0})
                        Physics2D.createBody(b,{type='Static'})
                        local collider=Physics2D.addCollider(a,'circle',{radius=0.5})
                        Physics2D.syncTransforms()
                        local hit=Physics2D.raycast({x=319,y=321},{x=1,y=0},3)
                        assert(hit and hit.entity==a and body:getMass()==2)
                        local joint=Physics2D.createJoint(a,'distance',{connected=b,distance=2})
                        assert(joint:isAlive() and collider:isAlive())
                        assert(not pcall(Physics2D.createJoint,a,'fixed',{connected=a}))
                        joint:remove(); assert(not joint:isAlive())
                        Resources.close(owner)
                        assert(not first:isAlive() and not collider:isAlive())
                    end}", "Test", true);
                    for (var i = 0; i < 60 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
                    Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
                }
                Assert.That(asset.FindAction("Gameplay/Jump").bindings[0].overridePath, Is.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }
    }
}
