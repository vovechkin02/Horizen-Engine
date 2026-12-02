using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates native predicate, branch abort and legacy normalization contracts.</summary>
    public sealed class CompletionThreePrioritySixTests
    {
        [Test]
        public void NativePredicatesAndMixedAbortModesValidate()
        {
            Run(@"return {main=function()
                local definition={blackboard={target={type='entity'},distance={type='number',value=20}},root={type='reactiveSelector',branchAborts={'lowerPriority','self'},guards={{all={{predicate='alive',target={var='target'}},{predicate='visible',target={var='target'},range={var='distance'},angle=90,mask=-1,offset={x=0,y=1,z=0}}}},true},children={{type='success'},{type='waitFrames',frames=30}}}}
                assert(Behavior.validate(definition))
                assert(Behavior.describeTask('reactiveSelector').fields.branchAborts.type=='abortModeList')
                definition.root.branchAborts={'both'};assert(not pcall(Behavior.validate,definition))
                definition.root.branchAborts={'both','self'}
                definition.root.guards[1]={predicate='visible',target={var='distance'},range=10,angle=90,mask=-1,offset={x=0,y=0,z=0}}
                assert(not pcall(Behavior.validate,definition))
                definition.root.guards[1]={predicate='arbitraryAction'};assert(not pcall(Behavior.validate,definition))
                definition.root.guards[1]={predicate='withinDistance',target={var='target'},range=-1};assert(not pcall(Behavior.validate,definition))
                definition.root.guards[1]={predicate='grounded'};assert(Behavior.validate(definition))
                definition.root.type='reactiveSequence';definition.root.branchAborts=nil;definition.root.abort='self'
                assert(Behavior.validate(definition))
                definition.root.abort='lowerPriority';assert(not pcall(Behavior.validate,definition))
                assert(Behavior.describeTask('Movement/InvestigateLastKnown').args.timeout=='number')
            end}");
        }

        [Test]
        public void LegacyMigrationPreservesReviewedSequenceAndBranchGuards()
        {
            Run(@"return {main=function()
                local legacy={schema=1,blackboard={ready={type='boolean',value=true}},root={task='Composites/Selector',abort='none',branchAborts={'lowerPriority','none'},guards={{var='ready'},true},children={{task='Composites/Sequence',abort='self',guards={{var='ready'},true},children={{task='success',id='check'},{task='waitFrames',fields={frames=30}}}},{task='failure'}}}}
                local report=Behavior.migrateLegacy(legacy)
                assert(report.definition.root.type=='reactiveSelector')
                assert(report.definition.root.branchAborts[1]=='lowerPriority')
                assert(report.definition.root.children[1].type=='reactiveSequence')
                assert(report.mappedNodes['1.1.1'].id=='check')
                assert(report.mappedTasks['Composites/Sequence']=='reactiveSequence')
                assert(Behavior.validate(report.definition))
                legacy.root.children[1].abort='both'
                assert(not pcall(Behavior.migrateLegacy,legacy))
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
