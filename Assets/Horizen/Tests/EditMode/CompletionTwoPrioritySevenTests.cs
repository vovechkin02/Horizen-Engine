using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace Horizen.Tests
{
    /// <summary>Validates managed camera layouts, independent input users and scoped physics construction.</summary>
    public sealed class CompletionTwoPrioritySevenTests
    {
        [Test]
        public void LayoutAndRuntimePhysics_ValidateAndRelease()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('completion2-p7')
                local first=Camera.create({name='Left',audioListener=true},owner)
                local second=Camera.create({name='Right',active=false,audioListener=true},owner)
                Camera.setLayout({first,second},'horizontal',1)
                assert(#Camera.getRendering()==2 and first.camera:isRendering() and second.camera:isRendering())
                assert(first.camera:getViewport().width==0.5 and second.camera:getViewport().x==0.5)
                assert(not pcall(Camera.setLayout,{first,first},'grid'))
                assert(#Camera.getRendering()==2)
                assert(not pcall(function() first.camera:configureView({targetDisplay=1}) end))
                Camera.clearLayout()
                assert(first.camera:getViewport().width==1 and #Camera.getRendering()==1)
                local actor=Entity.create({},owner)
                actor:addComponent('rigidbody')
                local collider=Physics.addCollider(actor,'capsule',{radius=0.2,height=1})
                collider:setMaterial({staticFriction=0.3,dynamicFriction=0.2,bounciness=0.5})
                assert(not pcall(function() collider:setMaterial({bounciness=2}) end))
                collider:clearMaterial()
                local hinge=Physics.createJoint(actor,'hinge',{})
                hinge:setMotor({speed=10,force=100})
                hinge:setLimits({min=-30,max=30})
                assert(not pcall(function() hinge:setLimits({min=30,max=-30}) end))
                local two=Entity.create({},owner)
                Physics2D.createBody(two,{gravityScale=0})
                local poly=Physics2D.addCollider(two,'polygon',{points={{x=0,y=0},{x=1,y=0},{x=0,y=1}}})
                poly:setMaterial({friction=0.5,bounciness=0.1})
                assert(not pcall(Physics2D.addCollider,two,'polygon',{points={{x=0,y=0},{x=0,y=0},{x=1,y=1}}}))
                Resources.close(owner)
                assert(not collider:isAlive() and not hinge:isAlive() and not poly:isAlive())
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void RuntimeInputAssetsAndDeviceAssignmentsAreIndependent()
        {
            var device = InputSystem.AddDevice<Gamepad>();
            try
            {
                var log = new RecordingGameLog();
                using var game = new GameApplication(log, new FakeAssetProvider());
                game.BeginStartup();
                game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                    local owner=Resources.createScope('runtime-input')
                    local spec={maps={{name='Gameplay',actions={{name='Jump',type='Button',bindings={'<Gamepad>/buttonSouth'}},{name='Move',type='Value',bindings={'<Gamepad>/leftStick'}}}}}}
                    local first=Input.create(spec,owner)
                    local second=Input.create(spec,owner)
                    assert(#first:getMaps()==1 and #first:getActions('Gameplay')==2)
                    first:createUser();second:createUser()
                    local id=" + device.deviceId + @"
                    first:assignDevices({id})
                    assert(#first:getDevices()==1 and first:getDevices()[1].id==id)
                    assert(not pcall(function() second:assignDevices({id}) end))
                    assert(#second:getDevices()==0)
                    assert(not pcall(function() first:assignDevices({id,id}) end))
                    first:close();second:assignDevices({id})
                    assert(#second:getDevices()==1)
                    Resources.close(owner)
                end}", "Test", true);
                for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
                Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            }
            finally { InputSystem.RemoveDevice(device); }
        }
    }
}
