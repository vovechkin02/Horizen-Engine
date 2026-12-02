using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Checks new detached controls, geometry validation and scoped resource cleanup.</summary>
    public sealed class PriorityEightRuntimeTests
    {
        [Test]
        public void DetachedControlsAndProceduralMesh_ValidateAndRelease()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('priority8')
                local doc=UI.createTree(owner)
                local root=doc:root()
                local range=root:add('minMaxSlider',{min=0,max=100,value={x=20,y=80}})
                assert(range:getValue().x==20 and range:getValue().y==80)
                assert(not pcall(function() range:setValue({x=90,y=10}) end))
                local radio=root:add('radioGroup',{choices={'A','B'},value=1})
                assert(radio:getValue()==1)
                assert(not pcall(function() radio:setValue(2) end))
                local vec=root:add('vector3Field',{value={x=1,y=2,z=3}})
                assert(vec:getValue().z==3)
                local double=root:add('doubleField',{value=1.234567890123})
                assert(math.abs(double:getValue()-1.234567890123)<0.00000001)
                local label=root:add('label',{text='demo',tooltip='tooltip'})
                label:setStyle({fontStyle='Bold',letterSpacing=1,visibility='Visible',borderTopLeftRadius=4})
                assert(not pcall(function() label:setStyle({visibility='invalid'}) end))
                local actor=Entity.create({name='MeshTest'},owner)
                actor:addComponent('meshFilter')
                local vertices={Vector3.new(0,0,0),Vector3.new(1,0,0),Vector3.new(0,1,0)}
                assert(not pcall(Graphics.bindMesh,actor,{vertices=vertices,triangles={1,2,4}},owner))
                local mesh=Graphics.bindMesh(actor,{vertices=vertices,triangles={1,2,3}},owner)
                assert(mesh:getVertexCount()==3 and mesh:getTriangleCount()==1)
                assert(not pcall(Graphics.bindMesh,actor,{vertices=vertices,triangles={1,2,3}},owner))
                assert(type(Screen.getHdr().available)=='boolean')
                assert(type(Graphics.supportsVolumes())=='boolean')
                mesh:close();assert(not mesh:isAlive())
                local second=Graphics.bindMesh(actor,{vertices=vertices,triangles={1,2,3}},owner)
                Resources.close(owner)
                assert(not second:isAlive() and not doc:isAlive())
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
