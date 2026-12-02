using System.Collections;
using System.Collections.Generic;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Horizen.Tests
{
    /// <summary>Exercises native construction, clone isolation and validated reconfiguration in Play Mode.</summary>
    public sealed class PriorityOneCharacterTests
    {
        [UnityTest]
        public IEnumerator ExplicitRig_ClonesAndReconfiguresNativeCharacter()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (EngineBootstrapper.Current == null || EngineBootstrapper.Current.State == GameState.Starting)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline));
                yield return null;
            }
            Assert.That(EngineBootstrapper.Current.State, Is.EqualTo(GameState.Running));
            var log = new TestLog();
            using var game = new GameApplication(log);
            game.BeginStartup();
            game.Start(GameManifest.Load(), @"return {main=function()
                local owner=Resources.createScope('priority-one-test')
                local character=await(Character.create({id='p1-rig',name='hz-p1-rig',model='prefabs/horizen-ragdoll-rig',controller='ai',health=false,standardAbilities=false,ragdoll={startOnDeath=false,bones={
                    {path='Hips',height=0.3,radius=0.08},{path='Hips/Spine',parent='Hips',height=0.3,radius=0.08}}}},owner))
                assert(character.ragdoll:isAvailable() and not character.ragdoll:isActive())
                await(Time.nextFrame()); await(Time.nextFrame())
                assert(character:reconfigure({locomotion={GravityAmount=8}}))
                assert(character.locomotion:getProperty('GravityAmount')==8)
                assert(not pcall(character.reconfigure,character,{locomotion={GravityAmount=9,UnknownProperty=1}}))
                assert(character.locomotion:getProperty('GravityAmount')==8)
                local clone=await(Character.clone(character,{id='p1-copy',name='hz-p1-copy'},owner))
                assert(clone~=character and clone.ragdoll:isAvailable())
                assert(type(Character.getDefinition(character))=='string')
                local stomp=character.effects:add('BossStomp',{RepeatCount=2,RepeatDelay=0.25,PositionalStrength={min=0.2,max=0.5}})
                assert(stomp:getType()=='BossStomp' and stomp:getProperty('RepeatCount')==2)
                character.effects:remove(stomp)
                local audio=await(character.effects:addAudio({'audio/horizen-tone'}))
                assert(audio:getType()=='PlayAudioClip')
                character.effects:remove(audio)
                local a=character.abilities:add('Generic',{StartType='Manual',StopType='Manual'})
                local b=character.abilities:add('Generic',{StartType='Manual',StopType='Manual'})
                local previous=b:getIndex()
                character.abilities:remove(a)
                assert(b:getIndex()==previous-1 and not pcall(a.getIndex,a))
                character.abilities:remove(b)
                Log.info('priority-one rig ready')
            end}", "Test", true);
            deadline = Time.realtimeSinceStartupAsDouble + 40;
            while (game.State == GameState.Starting && Time.realtimeSinceStartupAsDouble < deadline)
            {
                game.Tick(Time.deltaTime, Time.unscaledDeltaTime);
                yield return null;
            }
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
            Assert.That(log.Entries, Does.Contain("priority-one rig ready"));
            var original = GameObject.Find("hz-p1-rig");
            var clone = GameObject.Find("hz-p1-copy");
            Assert.That(original, Is.Not.Null);
            Assert.That(clone, Is.Not.Null);
            Assert.That(original.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(3));
            Assert.That(original.GetComponentsInChildren<CharacterJoint>(true).Length, Is.EqualTo(1));
            Assert.That(clone.GetComponentsInChildren<CharacterJoint>(true)[0], Is.Not.SameAs(original.GetComponentsInChildren<CharacterJoint>(true)[0]));
        }

        private sealed class TestLog : IGameLog
        {
            internal readonly List<string> Entries = new List<string>();
            internal readonly List<string> Errors = new List<string>();
            public void Info(string message) => Entries.Add(message);
            public void Warning(string message) => Entries.Add(message);
            public void Error(string message) => Errors.Add(message);
        }
    }
}
