using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using Horizen.Development;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Exercises detached collection controls, logical audio routing, edited geometry and developer tools.</summary>
    public sealed class CompletionTwoPriorityNineTests
    {
        [Test]
        public void TreeDataBusAndMeshUseValidatedScopedHandles()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('presentation')
                local document=UI.createTree(owner)
                local root=document:root()
                local tree=root:add('tree',{items={{id=1,text='Root',children={{id=2,text='Child'}}},{id=3,text='Other'}}})
                tree:expandTreeItem(1,true)
                tree:setValue(2)
                assert(tree:getValue()==2)
                assert(not pcall(tree.setTreeItems,tree,{{id=3,text='One'},{id=3,text='Two'}}))
                assert(tree:getValue()==2 and not pcall(tree.setValue,tree,99))
                tree:setValue(0);assert(tree:getValue()==0)
                local label=root:add('label',{text='Old'})
                label:applyData({hud={title='Ready'}},'hud.title','text')
                assert(label:getText()=='Ready')
                assert(not pcall(label.applyData,label,{},'bad.field','text'))
                assert(label:getText()=='Ready')
                local bus=Audio.createBus('music',{volume=0.5},owner)
                assert(Audio.getBus('music')==bus and bus:getVolume()==0.5)
                bus:setMuted(true);assert(bus:getMuted())
                assert(not pcall(Audio.createBus,'music',{},owner))
                local actor=Entity.create({},owner)
                actor:addComponent('meshFilter')
                local mesh=Graphics.bindMesh(actor,{vertices={Vector3.new(0,0,0),Vector3.new(1,0,0),Vector3.new(0,1,0)},triangles={1,2,3}},owner)
                assert(not pcall(mesh.updateVertices,mesh,{Vector3.new(0,0,0)}))
                mesh:updateVertices({Vector3.new(0,0,0),Vector3.new(2,0,0),Vector3.new(0,3,0)})
                assert(mesh:getBounds().x==2 and mesh:getBounds().y==3)
                assert(Diagnostics.getApiContracts('Graphics').createTexture.minArgs==1)
                assert(Diagnostics.getApiContracts('Modules').follow.maxArgs==2)
                Resources.close(owner)
                assert(not bus:isAlive() and Audio.getBus('music')==nil and not mesh:isAlive())
            end}", "Test", true);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }

        [Test]
        public void ModuleForwarderAndCheckpointExportFollowCurrentRevision()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"local forward=Modules.follow('test','value')
                return {main=function()
                    assert(forward()==1)
                    await(Time.nextFrame())
                    assert(forward()==2)
                    local score=42
                    await(DebugTools.checkpoint('inspect',{score=score}))
                    assert(score==42)
                end}", "Test", true, new Dictionary<string, string> { { "scripts/test", "return {value=function() return 1 end}" } });
            Assert.That(DevelopmentControl.Available, Is.True);
            var definitions = DevelopmentControl.ExportLuaDefinitions();
            StringAssert.Contains("---@meta", definitions);
            StringAssert.Contains("function Graphics.createTexture(options, scope)", definitions);
            StringAssert.Contains("---@class HorizenTextureOptions", definitions);
            StringAssert.Contains("function Modules.follow(name, member)", definitions);
            DevelopmentControl.Reload("test", "return {value=function() return 2 end}");
            DevelopmentControl.SetWatchNames(new[] { "score" });
            DevelopmentControl.SetBreakpoint("inspect", true);
            for (var i = 0; i < 20 && DevelopmentControl.GetPaused().Length == 0; i++) game.Tick(0.1, 0.1);
            var pauses = DevelopmentControl.GetPaused();
            Assert.That(pauses.Length, Is.EqualTo(1), string.Join("; ", log.Errors));
            StringAssert.Contains("score", pauses[0].StatePreview);
            Assert.That(pauses[0].Line, Is.GreaterThan(0));
            StringAssert.Contains("score", pauses[0].Watches);
            Assert.That(pauses[0].Stack, Is.Not.Empty);
            DevelopmentControl.Resume(pauses[0].Id);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
