using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates the extended native task schemas and match configuration lifecycle.</summary>
    public sealed class PriorityFiveRuntimeTests
    {
        [Test]
        public void TacticalCompletion_CompilesNewNativeTasksAndValidatesMatch()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local owner=Resources.createScope('priority5')
                assert(Deathmatch.getStatus().state=='idle')
                assert(not pcall(Deathmatch.configure,{duration=0,scoreLimit=1},owner))
                assert(Deathmatch.configure({duration=60,scoreLimit=3,respawnDelay=-1},owner))
                assert(not pcall(Deathmatch.configure,{duration=60,scoreLimit=3},owner))
                assert(not pcall(Deathmatch.start))
                local variables={targets={type='entityList',value={}},subject={type='entity'},goal={type='vector3',value=Vector3.zero()},slot={type='integer',value=0}}
                local function check(task,args,output)
                    local graph=Behavior.compile({blackboard=variables,root={type=task,args=args,output=output}},owner)
                    assert(graph.nodeCount>=1); Behavior.release(graph)
                end
                check('Movement/DiscoverTargets',{layers=-1,tag='',enemiesOnly=true},'targets')
                check('Movement/AdvancedSight',{candidates={var='targets'},layers=-1,tag='',distance=15,angle=90,mask=-1,eye=Vector3.zero(),bone='',twoDimensional=false},'subject')
                check('Movement/AdvancedHearing',{candidates={var='targets'},radius=15,threshold=0.1,mask=-1,occlusion=true},'subject')
                check('Movement/EmitNoise',{radius=10,duration=2})
                check('Movement/FindGeometryCover',{threat={var='subject'},radius=10,spacing=1,mask=-1},'goal')
                check('Movement/GeometryCover',{threat={var='subject'},radius=10,spacing=1,mask=-1,speed=3,arrival=1})
                check('Deathmatch/Actions/Team/RememberTarget',{subject={var='subject'},duration=5})
                check('Deathmatch/Actions/Team/RecallTarget',{},'subject')
                check('Deathmatch/Actions/Team/RecallPosition',{},'goal')
                check('Deathmatch/Actions/Attack/SelectInventoryWeapon',{subject={var='subject'},group=0,action=0,preferredRange=10,equipTimeout=5},'slot')
                check('Deathmatch/Actions/Attack/SelectGrenade',{subject={var='subject'},group=0,action=0,preferredRange=10,equipTimeout=5},'slot')
                check('Deathmatch/Actions/Attack/ReloadEquipped',{slot=0,action=0,timeout=5})
                check('Deathmatch/Actions/Attack/PreviewGrenade',{subject={var='subject'},slot=0,action=0,duration=2,mask=-1},'goal')
                check('Deathmatch/Actions/Attack/ThrowGrenadeSafely',{subject={var='subject'},slot=0,action=0,distance=20,angle=90,mask=-1,offset=Vector3.zero(),duration=1,flightTime=2,blastRadius=3,allies={}},nil)
                check('Deathmatch/Actions/Attack/CollectResource',{subject={var='subject'},distance=3})
                check('Deathmatch/Actions/Team/FindResource',{kind='ammo'},'subject')
                check('Deathmatch/Conditions/Attack/IsGrenadeSafe',{subject={var='subject'},blastRadius=3,allies={}})
                assert(not pcall(Behavior.compile,{root={type='Movement/AdvancedSight',args={}}}))
                Resources.close(owner); assert(Deathmatch.getStatus().state=='idle')
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
