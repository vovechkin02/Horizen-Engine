using Horizen.Configuration;
using Horizen.Core;
using Horizen.Development;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates automatic UI refresh, stable selection, hierarchical routing and mesh replacement.</summary>
    public sealed class CompletionThreePriorityNineTests
    {
        [Test]
        public void ScopedDataBindingAndKeyedRowsPreserveState()
        {
            Run(@"return {main=function()
                local owner=Resources.createScope('presentation-nine')
                local source=Resources.createScope('binding-source',owner)
                local document=UI.createTree(owner)
                local root=document:root()
                local model={hud={title='Initial',enabled=false}}
                local label=root:add('label')
                local toggle=root:add('toggle',{value=true})
                label:bindData(model,'hud.title','text','oneWay',source)
                toggle:bindData(model,'hud.enabled','value','oneWay',source)
                assert(label:getText()=='Initial' and not toggle:getValue())
                model.hud.title='Updated';model.hud.enabled=true
                await(Time.nextFrame());assert(label:getText()=='Updated' and toggle:getValue())
                model.hud={title='Replacement',enabled=false}
                await(Time.nextFrame());assert(label:getText()=='Replacement' and not toggle:getValue())
                assert(not pcall(label.bindData,label,model,'hud.missing','text'))
                local password=root:add('textField',{password=true})
                assert(not pcall(password.bindData,password,model,'hud.title','value','twoWay'))
                local list=root:add('list')
                list:setRows({{key='first',text='Same'},{key='second',text='Same'}})
                list:selectKey('second');assert(list:getSelectedKey()=='second' and list:getValue()==2)
                assert(not pcall(list.setRows,list,{{key='duplicate',text='A'},{key='duplicate',text='B'}}))
                assert(list:getSelectedKey()=='second')
                list:setRows({{key='second',text='Changed'},{key='first',text='Same'}})
                assert(list:getValue()==1 and list:getSelectedKey()=='second')
                list:setRows({{key='first',text='Same'}});assert(list:getSelectedKey()==nil)
                list:setRows({});assert(list:getValue()==0)
                Resources.close(source);model.hud.title='Ignored';await(Time.nextFrame())
                assert(label:getText()=='Replacement')
                Resources.close(owner)
            end}");
        }

        [Test]
        public void ParentAudioBusAndMeshTopologyPreserveOwnership()
        {
            Run(@"return {main=function()
                local owner=Resources.createScope('presentation-nine')
                local master=Audio.createBus('master',{volume=0.5},owner)
                local music=Audio.createBus('music',{parent='master',volume=0.4},owner)
                local ambient=Audio.createBus('ambient',{parent='music',volume=0.5},owner)
                assert(music:getParent()==master and ambient:getParent()==music)
                assert(math.abs(ambient:getEffectiveGain()-0.1)<0.001)
                master:setMuted(true);assert(ambient:getEffectiveGain()==0)
                master:setMuted(false);master:setVolume(0.25);assert(math.abs(ambient:getEffectiveGain()-0.05)<0.001)
                assert(not pcall(Audio.createBus,'orphan',{parent='missing'},owner))
                master:close();assert(not music:isAlive() and not ambient:isAlive() and Audio.getBus('ambient')==nil)
                local actor=Entity.create({},owner);actor:addComponent('meshFilter')
                local mesh=Graphics.bindMesh(actor,{vertices={Vector3.new(0,0,0),Vector3.new(1,0,0),Vector3.new(0,1,0)},triangles={1,2,3}},owner)
                assert(not pcall(mesh.replaceTopology,mesh,{vertices={Vector3.new(0,0,0),Vector3.new(1,0,0),Vector3.new(0,1,0)},triangles={1,2,4}}))
                assert(mesh:getVertexCount()==3 and mesh:getTriangleCount()==1)
                mesh:replaceTopology({vertices={Vector3.new(0,0,0),Vector3.new(2,0,0),Vector3.new(2,2,0),Vector3.new(0,2,0)},triangles={1,2,3,1,3,4}})
                assert(mesh:getVertexCount()==4 and mesh:getTriangleCount()==2 and mesh:getBounds().x==2)
                mesh:close();assert(not mesh:isAlive())
                Resources.close(owner)
            end}");
        }

        [Test]
        public void DiagnosticReportsExcludeMessagesAndPriorManifestLoads()
        {
            Assert.DoesNotThrow(() => GameManifest.Parse(GameManifestTests.ValidJson.Replace("0.1.0", "0.19.28")));
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                Log.info('private-message-do-not-export')
                local report=Diagnostics.getReport()
                assert(report.schema==1 and report.engineVersion=='ENGINE_VERSION')
                assert(report.stats.entities>=0 and report.logCounts.info>=1 and report.logs==nil)
                report.stats.entities=-10;assert(Diagnostics.getReport().stats.entities>=0)
                await(Time.nextFrame())
            end}".Replace("ENGINE_VERSION", GameManifest.EngineVersion), "Test", true);
            Assert.That(DevelopmentControl.Available, Is.True);
            var exported = DevelopmentControl.ExportDiagnosticReport();
            StringAssert.Contains(GameManifest.EngineVersion, exported);
            StringAssert.Contains("logCounts", exported);
            StringAssert.DoesNotContain("private-message-do-not-export", exported);
            var definitions = DevelopmentControl.ExportLuaDefinitions();
            StringAssert.Contains("bindData", definitions);
            StringAssert.Contains("getEffectiveGain", definitions);
            StringAssert.Contains("function Diagnostics.getReport()", definitions);
            for (var i = 0; i < 30 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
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
