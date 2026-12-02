using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace Horizen.Tests
{
    /// <summary>Checks runtime device schemes and advanced physics configuration contracts.</summary>
    public sealed class CompletionThreePrioritySevenTests
    {
        [Test]
        public void RuntimeSchemesRejectMismatchedDevicesWithoutChangingPairing()
        {
            var pad = InputSystem.AddDevice<Gamepad>();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                Run(@"return {main=function()
                    local spec={maps={{name='Game',actions={{name='Fire',type='Button',bindings={{path='<Gamepad>/buttonSouth',groups='Pad',interactions='press'},{path='<Keyboard>/space',groups='Keys'}}}}}},schemes={{name='Pad',devices={{path='<Gamepad>'}}},{name='Keys',devices={{path='<Keyboard>'}}}}}
                    local input=Input.create(spec);input:createUser()
                    assert(#input:getControlSchemes()==2)
                    input:assignDevices({DEVICE_PAD},'Pad')
                    assert(input:getControlScheme()=='Pad' and input:getDeviceStatus().paired==1)
                    assert(not pcall(function() input:assignDevices({DEVICE_KEY},'Pad') end))
                    assert(input:getDevices()[1].id==DEVICE_PAD and input:getControlScheme()=='Pad')
                    input:assignDevices({DEVICE_KEY},'Keys')
                    assert(input:getControlScheme()=='Keys' and input:getDevices()[1].id==DEVICE_KEY)
                    input:close()
                    spec.schemes[2].name='Pad';assert(not pcall(Input.create,spec))
                end}".Replace("DEVICE_PAD", pad.deviceId.ToString()).Replace("DEVICE_KEY", keyboard.deviceId.ToString()));
            }
            finally { InputSystem.RemoveDevice(pad); InputSystem.RemoveDevice(keyboard); }
        }

        [Test]
        public void ConfigurableJointLimitsValidateBeforeMutation()
        {
            Run(@"return {main=function()
                local owner=Resources.createScope('joint-limits')
                local body=Entity.create({},owner);body:addComponent('rigidbody')
                local joint=Physics.createJoint(body,'configurable',{})
                joint:configureAxes({x='Limited',angularX='Limited',angularY='Locked'})
                joint:configureLimits({linear={limit=2},lowX={limit=-30},highX={limit=45},linearSpring={spring=30,damping=5}})
                local config=joint:getConfiguration()
                assert(config.x=='Limited' and config.angularY=='Locked' and config.linear==2 and config.lowX==-30 and config.highX==45)
                assert(not pcall(function() joint:configureLimits({linear={limit=8},lowX={limit=60},highX={limit=30}}) end))
                assert(joint:getConfiguration().linear==2)
                assert(not pcall(function() joint:configureAxes({x='Free',y='wrong'}) end))
                assert(joint:getConfiguration().x=='Limited')
                local data={vertices={{x=0,y=0,z=0},{x=1,y=0,z=0},{x=0,y=1,z=0},{x=0,y=0,z=1}},triangles={1,3,2,1,2,4,1,4,3,2,3,4}}
                local collider=Physics.addMeshCollider(body,data)
                assert(collider:isAlive())
                data.triangles[1]=9;assert(not pcall(Physics.addMeshCollider,body,data))
                data.triangles[1]=1;data.convex=false;assert(not pcall(Physics.addMeshCollider,body,data))
                collider:remove();assert(not collider:isAlive())
                Resources.close(owner)
            end}");
        }

        private static void Run(string source)
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), source, "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
