using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates tactical task registration, schemas and native graph compilation.</summary>
    public sealed class StageSixteenRuntimeTests
    {
        [Test]
        public void TacticalTasks_CompileAndRejectInvalidOperands()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                assert(Behavior.describeTask('Movement/Seek').args.destination=='vector3')
                assert(Behavior.describeTask('Movement/CanSeeObject').output=='entity')
                assert(Behavior.describeTask('UCC/GetAttributeValue').output=='number')
                assert(Behavior.describeTask('Deathmatch/Actions/Attack/DetermineWeapon').output=='integer')
                local g=Behavior.compile({blackboard={candidates={type='entityList',value={}},target={type='entity'},amount={type='integer',value=0}},root={type='sequence',children={
                    {type='Movement/CanSeeObject',args={candidates={var='candidates'},distance=20,angle=90,mask=-1,offset=Vector3.zero()},output='target'},
                    {type='UCC/GetItemIdentifierAmount',args={itemId=7001},output='amount'},
                    {type='Deathmatch/Actions/Attack/Attack',args={subject={var='target'},slot=0,action=0,distance=20,angle=120,mask=-1,offset=Vector3.zero(),duration=1}}
                }}})
                assert(g.nodeCount==4); Behavior.release(g)
                assert(not pcall(Behavior.compile,{root={type='Movement/Seek',args={destination=0,speed=2,arrival=0.1}}}))
                assert(not pcall(Behavior.compile,{root={type='UCC/Heal',args={amount=5,unsafe=true}}}))
                assert(not pcall(Behavior.compile,{root={type='Movement/NavMeshMovement'}}))
                assert(not pcall(Behavior.compile,{root={type='Deathmatch/Actions/Attack/Unknown'}}))
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
