# Priority 4 core task coverage

Source inventory: `Assets/Behavior Designer/Runtime/Tasks` at repository commit `3e71093811aadfde62387bc3ad0ce0365026dd20`. This is a source-path-to-registration audit, not a behavioral equivalence or test-pass report. Signatures are adapted to the typed Lua schema; timing and abort semantics can differ.

**511 of 512 source entries have explicit mappings; the remaining EntryTask is represented implicitly by the native Unity Behavior root.** All 45 formerly outstanding paths are now registered. This is mapping coverage, not proof of exact semantic equivalence. Unity compilation and execution remain unverified. See Priority4.md for restrictions.

| Source path (without .cs) | Current mapping |
|---|---|
| `Actions/BehaviorTreeReference` | Named or inline subgraph |
| `Actions/Idle` | Typed task adapter |
| `Actions/Log` | Native flow mapping: `log` |
| `Actions/PerformInterruption` | Priority 4 typed task adapter |
| `Actions/Reflection/GetFieldValue` | Priority 4 typed accessor (restricted) |
| `Actions/Reflection/GetPropertyValue` | Priority 4 typed accessor (restricted) |
| `Actions/Reflection/InvokeMethod` | Priority 4 typed accessor (restricted) |
| `Actions/Reflection/SetFieldValue` | Priority 4 typed accessor (restricted) |
| `Actions/Reflection/SetPropertyValue` | Priority 4 typed accessor (restricted) |
| `Actions/RestartBehaviorTree` | Priority 4 typed task adapter |
| `Actions/SendEvent` | Typed task adapter |
| `Actions/StackedAction` | Native flow mapping: `sequence` |
| `Actions/StartBehaviorTree` | Priority 4 typed task adapter |
| `Actions/StopBehaviorTree` | Priority 4 typed task adapter |
| `Actions/Wait` | Native flow mapping: `wait` |
| `Composites/Parallel` | Native flow mapping: `parallel` |
| `Composites/ParallelComplete` | Native flow mapping: `parallelAny` |
| `Composites/ParallelSelector` | Native flow mapping: `parallelAnySuccess` |
| `Composites/PrioritySelector` | Native flow mapping: `prioritySelector` |
| `Composites/RandomSelector` | Native flow mapping: `randomSelector` |
| `Composites/RandomSequence` | Native flow mapping: `randomSequence` |
| `Composites/Selector` | Native flow mapping: `selector` |
| `Composites/SelectorEvaluator` | Native reevaluating composite |
| `Composites/Sequence` | Native flow mapping: `sequence` |
| `Composites/UtilitySelector` | Native flow mapping: `utilitySelector` |
| `Conditionals/HasReceivedEvent` | Typed task adapter |
| `Conditionals/Physics/HasEnteredCollision` | Typed task adapter |
| `Conditionals/Physics/HasEnteredCollision2D` | Typed task adapter |
| `Conditionals/Physics/HasEnteredTrigger` | Typed task adapter |
| `Conditionals/Physics/HasEnteredTrigger2D` | Typed task adapter |
| `Conditionals/Physics/HasExitedCollision` | Typed task adapter |
| `Conditionals/Physics/HasExitedCollision2D` | Typed task adapter |
| `Conditionals/Physics/HasExitedTrigger` | Typed task adapter |
| `Conditionals/Physics/HasExitedTrigger2D` | Typed task adapter |
| `Conditionals/RandomProbability` | Typed task adapter |
| `Conditionals/Reflection/CompareFieldValue` | Priority 4 typed accessor (restricted) |
| `Conditionals/Reflection/ComparePropertyValue` | Priority 4 typed accessor (restricted) |
| `Conditionals/StackedConditional` | Native flow mapping: `stackedConditional` |
| `Decorators/ConditionalEvaluator` | Native flow mapping: `conditionalEvaluator` |
| `Decorators/Cooldown` | Native flow mapping: `cooldown` |
| `Decorators/Interrupt` | Native keyed interruption decorator |
| `Decorators/Inverter` | Native flow mapping: `inverter` |
| `Decorators/Repeater` | Native flow mapping: `repeater` |
| `Decorators/ReturnFailure` | Native flow mapping: `returnFailure` |
| `Decorators/ReturnSuccess` | Native flow mapping: `succeeder` |
| `Decorators/TaskGuard` | Native flow mapping: `taskGuard` |
| `Decorators/UntilFailure` | Native flow mapping: `untilFailure` |
| `Decorators/UntilSuccess` | Native flow mapping: `untilSuccess` |
| `EntryTask` | Implicit graph root; no explicit task |
| `Unity/Animation/Blend` | Typed task adapter |
| `Unity/Animation/CrossFade` | Typed task adapter |
| `Unity/Animation/CrossFadeQueued` | Typed task adapter |
| `Unity/Animation/GetAnimatePhysics` | Priority 4 typed task adapter |
| `Unity/Animation/IsPlaying` | Typed task adapter |
| `Unity/Animation/Play` | Typed task adapter |
| `Unity/Animation/PlayQueued` | Typed task adapter |
| `Unity/Animation/Rewind` | Typed task adapter |
| `Unity/Animation/Sample` | Typed task adapter |
| `Unity/Animation/SetAnimatePhysics` | Priority 4 typed task adapter |
| `Unity/Animation/SetWrapMode` | Typed task adapter |
| `Unity/Animation/Stop` | Typed task adapter |
| `Unity/Animator/CrossFade` | Typed task adapter |
| `Unity/Animator/GetApplyRootMotion` | Typed task adapter |
| `Unity/Animator/GetBoolParameter` | Typed task adapter |
| `Unity/Animator/GetDeltaPosition` | Typed task adapter |
| `Unity/Animator/GetDeltaRotation` | Typed task adapter |
| `Unity/Animator/GetFloatParameter` | Typed task adapter |
| `Unity/Animator/GetGravityWeight` | Typed task adapter |
| `Unity/Animator/GetIntegerParameter` | Typed task adapter |
| `Unity/Animator/GetLayerWeight` | Typed task adapter |
| `Unity/Animator/GetSpeed` | Typed task adapter |
| `Unity/Animator/GetStringToHash` | Typed task adapter |
| `Unity/Animator/InterruptMatchTarget` | Typed task adapter |
| `Unity/Animator/IsInTransition` | Typed task adapter |
| `Unity/Animator/IsName` | Typed task adapter |
| `Unity/Animator/IsParameterControlledByCurve` | Typed task adapter |
| `Unity/Animator/MatchTarget` | Priority 4 typed task adapter |
| `Unity/Animator/Play` | Typed task adapter |
| `Unity/Animator/SetApplyRootMotion` | Typed task adapter |
| `Unity/Animator/SetBoolParameter` | Typed task adapter |
| `Unity/Animator/SetFloatParameter` | Typed task adapter |
| `Unity/Animator/SetIntegerParameter` | Typed task adapter |
| `Unity/Animator/SetLayerWeight` | Typed task adapter |
| `Unity/Animator/SetLookAtPosition` | Typed task adapter |
| `Unity/Animator/SetLookAtWeight` | Typed task adapter |
| `Unity/Animator/SetSpeed` | Typed task adapter |
| `Unity/Animator/SetTrigger` | Typed task adapter |
| `Unity/Animator/StartPlayback` | Typed task adapter |
| `Unity/Animator/StartRecording` | Typed task adapter |
| `Unity/Animator/StopPlayback` | Typed task adapter |
| `Unity/Animator/StopRecording` | Typed task adapter |
| `Unity/Animator/WaitForState` | Typed task adapter |
| `Unity/AudioSource/GetIgnoreListenerPause` | Typed task adapter |
| `Unity/AudioSource/GetIgnoreListenerVolume` | Typed task adapter |
| `Unity/AudioSource/GetLoop` | Typed task adapter |
| `Unity/AudioSource/GetMaxDistance` | Typed task adapter |
| `Unity/AudioSource/GetMinDistance` | Typed task adapter |
| `Unity/AudioSource/GetMute` | Typed task adapter |
| `Unity/AudioSource/GetPitch` | Typed task adapter |
| `Unity/AudioSource/GetPriority` | Typed task adapter |
| `Unity/AudioSource/GetSpread` | Typed task adapter |
| `Unity/AudioSource/GetTime` | Typed task adapter |
| `Unity/AudioSource/GetTimeSamples` | Typed task adapter |
| `Unity/AudioSource/GetVolume` | Typed task adapter |
| `Unity/AudioSource/IsPlaying` | Typed task adapter |
| `Unity/AudioSource/Pause` | Typed task adapter |
| `Unity/AudioSource/Play` | Typed task adapter |
| `Unity/AudioSource/PlayDelayed` | Typed task adapter |
| `Unity/AudioSource/PlayOneShot` | Priority 4 typed task adapter |
| `Unity/AudioSource/PlayScheduled` | Typed task adapter |
| `Unity/AudioSource/SetAudioClip` | Priority 4 typed task adapter |
| `Unity/AudioSource/SetIgnoreListenerPause` | Typed task adapter |
| `Unity/AudioSource/SetIgnoreListenerVolume` | Typed task adapter |
| `Unity/AudioSource/SetLoop` | Typed task adapter |
| `Unity/AudioSource/SetMaxDistance` | Typed task adapter |
| `Unity/AudioSource/SetMinDistance` | Typed task adapter |
| `Unity/AudioSource/SetMute` | Typed task adapter |
| `Unity/AudioSource/SetPitch` | Typed task adapter |
| `Unity/AudioSource/SetPriority` | Typed task adapter |
| `Unity/AudioSource/SetRolloffMode` | Typed task adapter |
| `Unity/AudioSource/SetScheduledEndTime` | Typed task adapter |
| `Unity/AudioSource/SetScheduledStartTime` | Typed task adapter |
| `Unity/AudioSource/SetSpread` | Typed task adapter |
| `Unity/AudioSource/SetTime` | Typed task adapter |
| `Unity/AudioSource/SetVelocityUpdateMode` | Typed task adapter |
| `Unity/AudioSource/SetVolume` | Typed task adapter |
| `Unity/AudioSource/Stop` | Typed task adapter |
| `Unity/Behaviour/GetEnabled` | Typed task adapter |
| `Unity/Behaviour/IsEnabled` | Typed task adapter |
| `Unity/Behaviour/SetEnabled` | Typed task adapter |
| `Unity/BoxCollider/GetCenter` | Typed task adapter |
| `Unity/BoxCollider/GetSize` | Typed task adapter |
| `Unity/BoxCollider/SetCenter` | Typed task adapter |
| `Unity/BoxCollider/SetSize` | Typed task adapter |
| `Unity/BoxCollider2D/GetSize` | Typed task adapter |
| `Unity/BoxCollider2D/SetSize` | Typed task adapter |
| `Unity/CapsuleCollider/GetCenter` | Typed task adapter |
| `Unity/CapsuleCollider/GetDirection` | Typed task adapter |
| `Unity/CapsuleCollider/GetHeight` | Typed task adapter |
| `Unity/CapsuleCollider/GetRadius` | Typed task adapter |
| `Unity/CapsuleCollider/SetCenter` | Typed task adapter |
| `Unity/CapsuleCollider/SetDirection` | Typed task adapter |
| `Unity/CapsuleCollider/SetHeight` | Typed task adapter |
| `Unity/CapsuleCollider/SetRadius` | Typed task adapter |
| `Unity/CharacterController/GetCenter` | Typed task adapter |
| `Unity/CharacterController/GetHeight` | Typed task adapter |
| `Unity/CharacterController/GetRadius` | Typed task adapter |
| `Unity/CharacterController/GetSlopeLimit` | Typed task adapter |
| `Unity/CharacterController/GetStepOffset` | Typed task adapter |
| `Unity/CharacterController/GetVelocity` | Typed task adapter |
| `Unity/CharacterController/HasColliderHit` | Typed task adapter |
| `Unity/CharacterController/IsGrounded` | Typed task adapter |
| `Unity/CharacterController/Move` | Typed task adapter |
| `Unity/CharacterController/SetCenter` | Typed task adapter |
| `Unity/CharacterController/SetHeight` | Typed task adapter |
| `Unity/CharacterController/SetRadius` | Typed task adapter |
| `Unity/CharacterController/SetSlopeLimit` | Typed task adapter |
| `Unity/CharacterController/SetStepOffset` | Typed task adapter |
| `Unity/CharacterController/SimpleMove` | Typed task adapter |
| `Unity/CircleCollider2D/GetOffset` | Typed task adapter |
| `Unity/CircleCollider2D/GetRadius` | Typed task adapter |
| `Unity/CircleCollider2D/SetOffset` | Typed task adapter |
| `Unity/CircleCollider2D/SetRadius` | Typed task adapter |
| `Unity/Collider/GetEnabled` | Typed task adapter |
| `Unity/Collider/SetEnabled` | Typed task adapter |
| `Unity/Debug/DrawLine` | Typed task adapter |
| `Unity/Debug/DrawRay` | Typed task adapter |
| `Unity/Debug/LogFormat` | Typed task adapter |
| `Unity/Debug/LogValue` | Typed task adapter |
| `Unity/GameObject/ActiveInHierarchy` | Typed task adapter |
| `Unity/GameObject/ActiveSelf` | Typed task adapter |
| `Unity/GameObject/CompareLayer` | Typed task adapter |
| `Unity/GameObject/CompareTag` | Typed task adapter |
| `Unity/GameObject/Destroy` | Priority 4 typed task adapter |
| `Unity/GameObject/DestroyImmediate` | Priority 4 safe adapted semantics |
| `Unity/GameObject/Find` | Typed task adapter |
| `Unity/GameObject/FindGameObjectsWithTag` | Typed task adapter |
| `Unity/GameObject/FindWithTag` | Typed task adapter |
| `Unity/GameObject/GetComponent` | Priority 4 typed task adapter |
| `Unity/GameObject/GetTag` | Typed task adapter |
| `Unity/GameObject/Instantiate` | Priority 4 typed task adapter |
| `Unity/GameObject/SendMessage` | Priority 4 safe adapted semantics |
| `Unity/GameObject/SetActive` | Priority 4 typed task adapter |
| `Unity/GameObject/SetTag` | Typed task adapter |
| `Unity/Input/GetAcceleration` | Typed task adapter |
| `Unity/Input/GetAxis` | Typed task adapter |
| `Unity/Input/GetAxisRaw` | Typed task adapter |
| `Unity/Input/GetButton` | Typed task adapter |
| `Unity/Input/GetKey` | Typed task adapter |
| `Unity/Input/GetMouseButton` | Typed task adapter |
| `Unity/Input/GetMousePosition` | Typed task adapter |
| `Unity/Input/IsButtonDown` | Typed task adapter |
| `Unity/Input/IsButtonUp` | Typed task adapter |
| `Unity/Input/IsKeyDown` | Typed task adapter |
| `Unity/Input/IsKeyUp` | Typed task adapter |
| `Unity/Input/IsMouseDown` | Typed task adapter |
| `Unity/Input/IsMouseUp` | Typed task adapter |
| `Unity/LayerMask/GetLayer` | Typed task adapter |
| `Unity/LayerMask/SetLayer` | Typed task adapter |
| `Unity/Light/GetColor` | Typed task adapter |
| `Unity/Light/GetCookieSize` | Typed task adapter |
| `Unity/Light/GetIntensity` | Typed task adapter |
| `Unity/Light/GetRange` | Typed task adapter |
| `Unity/Light/GetShadowBias` | Typed task adapter |
| `Unity/Light/GetShadowStrength` | Typed task adapter |
| `Unity/Light/GetSpotAngle` | Typed task adapter |
| `Unity/Light/SetColor` | Typed task adapter |
| `Unity/Light/SetCookie` | Priority 4 typed task adapter |
| `Unity/Light/SetCookieSize` | Typed task adapter |
| `Unity/Light/SetCullingMask` | Typed task adapter |
| `Unity/Light/SetIntensity` | Typed task adapter |
| `Unity/Light/SetRange` | Typed task adapter |
| `Unity/Light/SetShadowBias` | Typed task adapter |
| `Unity/Light/SetShadowStrength` | Typed task adapter |
| `Unity/Light/SetShadows` | Typed task adapter |
| `Unity/Light/SetSpotAngle` | Typed task adapter |
| `Unity/Light/SetType` | Typed task adapter |
| `Unity/Math/BoolComparison` | Typed task adapter |
| `Unity/Math/BoolFlip` | Typed task adapter |
| `Unity/Math/BoolOperator` | Typed task adapter |
| `Unity/Math/FloatAbs` | Typed task adapter |
| `Unity/Math/FloatClamp` | Typed task adapter |
| `Unity/Math/FloatComparison` | Typed task adapter |
| `Unity/Math/FloatOperator` | Typed task adapter |
| `Unity/Math/IntAbs` | Typed task adapter |
| `Unity/Math/IntClamp` | Typed task adapter |
| `Unity/Math/IntComparison` | Typed task adapter |
| `Unity/Math/IntOperator` | Typed task adapter |
| `Unity/Math/IsFloatPositive` | Typed task adapter |
| `Unity/Math/IsIntPositive` | Typed task adapter |
| `Unity/Math/Lerp` | Typed task adapter |
| `Unity/Math/LerpAngle` | Typed task adapter |
| `Unity/Math/RandomBool` | Typed task adapter |
| `Unity/Math/RandomFloat` | Typed task adapter |
| `Unity/Math/RandomInt` | Typed task adapter |
| `Unity/Math/SetBool` | Typed task adapter |
| `Unity/Math/SetFloat` | Typed task adapter |
| `Unity/Math/SetInt` | Typed task adapter |
| `Unity/NavMeshAgent/GetAcceleration` | Typed task adapter |
| `Unity/NavMeshAgent/GetAngularSpeed` | Typed task adapter |
| `Unity/NavMeshAgent/GetDestination` | Typed task adapter |
| `Unity/NavMeshAgent/GetIsStopped` | Typed task adapter |
| `Unity/NavMeshAgent/GetRemainingDistance` | Typed task adapter |
| `Unity/NavMeshAgent/GetSpeed` | Typed task adapter |
| `Unity/NavMeshAgent/IsStopped` | Typed task adapter |
| `Unity/NavMeshAgent/Move` | Typed task adapter |
| `Unity/NavMeshAgent/ResetPath` | Typed task adapter |
| `Unity/NavMeshAgent/Resume` | Typed task adapter |
| `Unity/NavMeshAgent/SetAcceleration` | Typed task adapter |
| `Unity/NavMeshAgent/SetAngularSpeed` | Typed task adapter |
| `Unity/NavMeshAgent/SetDestination` | Typed task adapter |
| `Unity/NavMeshAgent/SetIsStopped` | Typed task adapter |
| `Unity/NavMeshAgent/SetSpeed` | Typed task adapter |
| `Unity/NavMeshAgent/Stop` | Typed task adapter |
| `Unity/NavMeshAgent/Warp` | Typed task adapter |
| `Unity/ParticleSystem/Clear` | Typed task adapter |
| `Unity/ParticleSystem/GetDuration` | Typed task adapter |
| `Unity/ParticleSystem/GetEnableEmission` | Typed task adapter |
| `Unity/ParticleSystem/GetLoop` | Typed task adapter |
| `Unity/ParticleSystem/GetMaxParticles` | Typed task adapter |
| `Unity/ParticleSystem/GetParticleCount` | Typed task adapter |
| `Unity/ParticleSystem/GetPlaybackSpeed` | Typed task adapter |
| `Unity/ParticleSystem/GetTime` | Typed task adapter |
| `Unity/ParticleSystem/IsAlive` | Typed task adapter |
| `Unity/ParticleSystem/IsPaused` | Typed task adapter |
| `Unity/ParticleSystem/IsPlaying` | Typed task adapter |
| `Unity/ParticleSystem/IsStopped` | Typed task adapter |
| `Unity/ParticleSystem/Pause` | Typed task adapter |
| `Unity/ParticleSystem/Play` | Typed task adapter |
| `Unity/ParticleSystem/SetEnableEmission` | Typed task adapter |
| `Unity/ParticleSystem/SetLoop` | Typed task adapter |
| `Unity/ParticleSystem/SetMaxParticles` | Typed task adapter |
| `Unity/ParticleSystem/SetPlaybackSpeed` | Typed task adapter |
| `Unity/ParticleSystem/SetStartColor` | Typed task adapter |
| `Unity/ParticleSystem/SetStartDelay` | Typed task adapter |
| `Unity/ParticleSystem/SetStartLifetime` | Typed task adapter |
| `Unity/ParticleSystem/SetStartRotation` | Typed task adapter |
| `Unity/ParticleSystem/SetStartSize` | Typed task adapter |
| `Unity/ParticleSystem/SetStartSpeed` | Typed task adapter |
| `Unity/ParticleSystem/SetTime` | Typed task adapter |
| `Unity/ParticleSystem/Simulate` | Typed task adapter |
| `Unity/ParticleSystem/Stop` | Typed task adapter |
| `Unity/Physics/Linecast` | Typed task adapter |
| `Unity/Physics/Raycast` | Typed task adapter |
| `Unity/Physics/Spherecast` | Typed task adapter |
| `Unity/Physics2D/Circlecast` | Typed task adapter |
| `Unity/Physics2D/Linecast` | Typed task adapter |
| `Unity/Physics2D/Raycast` | Typed task adapter |
| `Unity/PlayerPrefs/DeleteAll` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/DeleteKey` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/GetFloat` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/GetInt` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/GetString` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/HasKey` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/Save` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/SetFloat` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/SetInt` | Priority 4 game-isolated preference adapter |
| `Unity/PlayerPrefs/SetString` | Priority 4 game-isolated preference adapter |
| `Unity/Quaternion/Angle` | Typed task adapter |
| `Unity/Quaternion/AngleAxis` | Typed task adapter |
| `Unity/Quaternion/Dot` | Typed task adapter |
| `Unity/Quaternion/Euler` | Typed task adapter |
| `Unity/Quaternion/FromToRotation` | Typed task adapter |
| `Unity/Quaternion/Identity` | Typed task adapter |
| `Unity/Quaternion/Inverse` | Typed task adapter |
| `Unity/Quaternion/Lerp` | Typed task adapter |
| `Unity/Quaternion/LookRotation` | Typed task adapter |
| `Unity/Quaternion/RotateTowards` | Typed task adapter |
| `Unity/Quaternion/Slerp` | Typed task adapter |
| `Unity/Renderer/IsVisible` | Typed task adapter |
| `Unity/Renderer/SetMaterial` | Priority 4 typed task adapter |
| `Unity/Rigidbody/AddExplosionForce` | Typed task adapter |
| `Unity/Rigidbody/AddForce` | Typed task adapter |
| `Unity/Rigidbody/AddForceAtPosition` | Typed task adapter |
| `Unity/Rigidbody/AddRelativeForce` | Typed task adapter |
| `Unity/Rigidbody/AddRelativeTorque` | Typed task adapter |
| `Unity/Rigidbody/AddTorque` | Typed task adapter |
| `Unity/Rigidbody/GetAngularDamping` | Typed task adapter |
| `Unity/Rigidbody/GetAngularDrag` | Typed task adapter |
| `Unity/Rigidbody/GetAngularVelocity` | Typed task adapter |
| `Unity/Rigidbody/GetCenterOfMass` | Typed task adapter |
| `Unity/Rigidbody/GetDrag` | Typed task adapter |
| `Unity/Rigidbody/GetFreezeRotation` | Typed task adapter |
| `Unity/Rigidbody/GetIsKinematic` | Typed task adapter |
| `Unity/Rigidbody/GetLinearDamping` | Typed task adapter |
| `Unity/Rigidbody/GetLinearVelocity` | Typed task adapter |
| `Unity/Rigidbody/GetMass` | Typed task adapter |
| `Unity/Rigidbody/GetPosition` | Typed task adapter |
| `Unity/Rigidbody/GetRotation` | Typed task adapter |
| `Unity/Rigidbody/GetUseGravity` | Typed task adapter |
| `Unity/Rigidbody/GetVelocity` | Typed task adapter |
| `Unity/Rigidbody/IsKinematic` | Typed task adapter |
| `Unity/Rigidbody/IsSleeping` | Typed task adapter |
| `Unity/Rigidbody/MovePosition` | Typed task adapter |
| `Unity/Rigidbody/MoveRotation` | Typed task adapter |
| `Unity/Rigidbody/SetAngularDamping` | Typed task adapter |
| `Unity/Rigidbody/SetAngularDrag` | Typed task adapter |
| `Unity/Rigidbody/SetAngularVelocity` | Typed task adapter |
| `Unity/Rigidbody/SetCenterOfMass` | Typed task adapter |
| `Unity/Rigidbody/SetConstraints` | Typed task adapter |
| `Unity/Rigidbody/SetDamping` | Typed task adapter |
| `Unity/Rigidbody/SetDrag` | Typed task adapter |
| `Unity/Rigidbody/SetFreezeRotation` | Typed task adapter |
| `Unity/Rigidbody/SetIsKinematic` | Typed task adapter |
| `Unity/Rigidbody/SetLinearVelocity` | Typed task adapter |
| `Unity/Rigidbody/SetMass` | Typed task adapter |
| `Unity/Rigidbody/SetPosition` | Typed task adapter |
| `Unity/Rigidbody/SetRotation` | Typed task adapter |
| `Unity/Rigidbody/SetUseGravity` | Typed task adapter |
| `Unity/Rigidbody/SetVelocity` | Typed task adapter |
| `Unity/Rigidbody/Sleep` | Typed task adapter |
| `Unity/Rigidbody/UseGravity` | Typed task adapter |
| `Unity/Rigidbody/WakeUp` | Typed task adapter |
| `Unity/Rigidbody2D/AddForce` | Typed task adapter |
| `Unity/Rigidbody2D/AddForceAtPosition` | Typed task adapter |
| `Unity/Rigidbody2D/AddTorque` | Typed task adapter |
| `Unity/Rigidbody2D/GetAngularDamping` | Typed task adapter |
| `Unity/Rigidbody2D/GetAngularDrag` | Typed task adapter |
| `Unity/Rigidbody2D/GetAngularVelocity` | Typed task adapter |
| `Unity/Rigidbody2D/GetDrag` | Typed task adapter |
| `Unity/Rigidbody2D/GetGravtyScale` | Typed task adapter |
| `Unity/Rigidbody2D/GetIsKinematic` | Typed task adapter |
| `Unity/Rigidbody2D/GetLinearDamping` | Typed task adapter |
| `Unity/Rigidbody2D/GetLinearVelocity` | Typed task adapter |
| `Unity/Rigidbody2D/GetMass` | Typed task adapter |
| `Unity/Rigidbody2D/GetPosition` | Typed task adapter |
| `Unity/Rigidbody2D/GetRigidbodyType` | Typed task adapter |
| `Unity/Rigidbody2D/GetRotation` | Typed task adapter |
| `Unity/Rigidbody2D/GetVelocity` | Typed task adapter |
| `Unity/Rigidbody2D/IsKinematic` | Typed task adapter |
| `Unity/Rigidbody2D/IsSleeping` | Typed task adapter |
| `Unity/Rigidbody2D/MovePosition` | Typed task adapter |
| `Unity/Rigidbody2D/MoveRotation` | Typed task adapter |
| `Unity/Rigidbody2D/SetAngularDamping` | Typed task adapter |
| `Unity/Rigidbody2D/SetAngularDrag` | Typed task adapter |
| `Unity/Rigidbody2D/SetAngularVelocity` | Typed task adapter |
| `Unity/Rigidbody2D/SetDrag` | Typed task adapter |
| `Unity/Rigidbody2D/SetGravityScale` | Typed task adapter |
| `Unity/Rigidbody2D/SetIsKinematic` | Typed task adapter |
| `Unity/Rigidbody2D/SetLinearDamping` | Typed task adapter |
| `Unity/Rigidbody2D/SetLinearVelocity` | Typed task adapter |
| `Unity/Rigidbody2D/SetMass` | Typed task adapter |
| `Unity/Rigidbody2D/SetRigidbodyType` | Typed task adapter |
| `Unity/Rigidbody2D/SetVelocity` | Typed task adapter |
| `Unity/Rigidbody2D/Sleep` | Typed task adapter |
| `Unity/Rigidbody2D/WakeUp` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedBool` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedColor` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedFloat` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedGameObject` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedGameObjectList` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedInt` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedObject` | Priority 4 typed task adapter |
| `Unity/SharedVariables/CompareSharedObjectList` | Priority 4 typed task adapter |
| `Unity/SharedVariables/CompareSharedQuaternion` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedRect` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedString` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedTransform` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedTransformList` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedVector2` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedVector3` | Typed task adapter |
| `Unity/SharedVariables/CompareSharedVector4` | Typed task adapter |
| `Unity/SharedVariables/SetSharedBool` | Typed task adapter |
| `Unity/SharedVariables/SetSharedColor` | Typed task adapter |
| `Unity/SharedVariables/SetSharedFloat` | Typed task adapter |
| `Unity/SharedVariables/SetSharedGameObject` | Typed task adapter |
| `Unity/SharedVariables/SetSharedGameObjectList` | Typed task adapter |
| `Unity/SharedVariables/SetSharedInt` | Typed task adapter |
| `Unity/SharedVariables/SetSharedObject` | Priority 4 typed task adapter |
| `Unity/SharedVariables/SetSharedObjectList` | Priority 4 typed task adapter |
| `Unity/SharedVariables/SetSharedQuaternion` | Typed task adapter |
| `Unity/SharedVariables/SetSharedRect` | Typed task adapter |
| `Unity/SharedVariables/SetSharedString` | Typed task adapter |
| `Unity/SharedVariables/SetSharedTransform` | Typed task adapter |
| `Unity/SharedVariables/SetSharedTransformList` | Typed task adapter |
| `Unity/SharedVariables/SetSharedVector2` | Typed task adapter |
| `Unity/SharedVariables/SetSharedVector3` | Typed task adapter |
| `Unity/SharedVariables/SetSharedVector4` | Typed task adapter |
| `Unity/SharedVariables/SharedGameObjectToTransform` | Typed task adapter |
| `Unity/SharedVariables/SharedGameObjectsToGameObjectList` | Typed task adapter |
| `Unity/SharedVariables/SharedTransformToGameObject` | Typed task adapter |
| `Unity/SharedVariables/SharedTransformsToTransformList` | Typed task adapter |
| `Unity/SphereCollider/GetCenter` | Typed task adapter |
| `Unity/SphereCollider/GetRadius` | Typed task adapter |
| `Unity/SphereCollider/SetCenter` | Typed task adapter |
| `Unity/SphereCollider/SetRadius` | Typed task adapter |
| `Unity/String/BuildString` | Typed task adapter |
| `Unity/String/CompareTo` | Typed task adapter |
| `Unity/String/Format` | Typed task adapter |
| `Unity/String/GetLength` | Typed task adapter |
| `Unity/String/GetRandomString` | Typed task adapter |
| `Unity/String/GetSubstring` | Typed task adapter |
| `Unity/String/IsNullOrEmpty` | Typed task adapter |
| `Unity/String/Replace` | Typed task adapter |
| `Unity/String/SetString` | Typed task adapter |
| `Unity/Time/GetDeltaTime` | Typed task adapter |
| `Unity/Time/GetRealtimeSinceStartup` | Typed task adapter |
| `Unity/Time/GetTime` | Typed task adapter |
| `Unity/Time/GetTimeScale` | Typed task adapter |
| `Unity/Time/SetTimeScale` | Priority 4 typed task adapter |
| `Unity/Timeline/IsPaused` | Typed task adapter |
| `Unity/Timeline/IsPlaying` | Typed task adapter |
| `Unity/Timeline/Pause` | Typed task adapter |
| `Unity/Timeline/Play` | Typed task adapter |
| `Unity/Timeline/Resume` | Typed task adapter |
| `Unity/Timeline/Stop` | Typed task adapter |
| `Unity/Transform/Find` | Typed task adapter |
| `Unity/Transform/GetAngleToTarget` | Typed task adapter |
| `Unity/Transform/GetChild` | Typed task adapter |
| `Unity/Transform/GetChildCount` | Typed task adapter |
| `Unity/Transform/GetEulerAngles` | Typed task adapter |
| `Unity/Transform/GetForwardVector` | Typed task adapter |
| `Unity/Transform/GetLocalEulerAngles` | Typed task adapter |
| `Unity/Transform/GetLocalPosition` | Typed task adapter |
| `Unity/Transform/GetLocalRotation` | Typed task adapter |
| `Unity/Transform/GetLocalScale` | Typed task adapter |
| `Unity/Transform/GetParent` | Typed task adapter |
| `Unity/Transform/GetPosition` | Typed task adapter |
| `Unity/Transform/GetRightVector` | Typed task adapter |
| `Unity/Transform/GetRotation` | Typed task adapter |
| `Unity/Transform/GetUpVector` | Typed task adapter |
| `Unity/Transform/IsChildOf` | Typed task adapter |
| `Unity/Transform/LookAt` | Typed task adapter |
| `Unity/Transform/Rotate` | Typed task adapter |
| `Unity/Transform/RotateAround` | Typed task adapter |
| `Unity/Transform/SetEulerAngles` | Typed task adapter |
| `Unity/Transform/SetForwardVector` | Typed task adapter |
| `Unity/Transform/SetLocalEulerAngles` | Typed task adapter |
| `Unity/Transform/SetLocalPosition` | Typed task adapter |
| `Unity/Transform/SetLocalRotation` | Typed task adapter |
| `Unity/Transform/SetLocalScale` | Typed task adapter |
| `Unity/Transform/SetParent` | Priority 4 typed task adapter |
| `Unity/Transform/SetPosition` | Typed task adapter |
| `Unity/Transform/SetRightVector` | Typed task adapter |
| `Unity/Transform/SetRotation` | Typed task adapter |
| `Unity/Transform/SetUpVector` | Typed task adapter |
| `Unity/Transform/Translate` | Typed task adapter |
| `Unity/Vector2/ClampMagnitude` | Typed task adapter |
| `Unity/Vector2/Distance` | Typed task adapter |
| `Unity/Vector2/Dot` | Typed task adapter |
| `Unity/Vector2/GetMagnitude` | Typed task adapter |
| `Unity/Vector2/GetRightVector` | Typed task adapter |
| `Unity/Vector2/GetSqrMagnitude` | Typed task adapter |
| `Unity/Vector2/GetUpVector` | Typed task adapter |
| `Unity/Vector2/GetVector3` | Typed task adapter |
| `Unity/Vector2/GetXY` | Priority 4 typed task adapter |
| `Unity/Vector2/Lerp` | Typed task adapter |
| `Unity/Vector2/MoveTowards` | Typed task adapter |
| `Unity/Vector2/Multiply` | Typed task adapter |
| `Unity/Vector2/Normalize` | Typed task adapter |
| `Unity/Vector2/Operator` | Typed task adapter |
| `Unity/Vector2/SetValue` | Typed task adapter |
| `Unity/Vector2/SetXY` | Typed task adapter |
| `Unity/Vector3/Angle` | Typed task adapter |
| `Unity/Vector3/ClampMagnitude` | Typed task adapter |
| `Unity/Vector3/Distance` | Typed task adapter |
| `Unity/Vector3/Dot` | Typed task adapter |
| `Unity/Vector3/GetForwardVector` | Typed task adapter |
| `Unity/Vector3/GetMagnitude` | Typed task adapter |
| `Unity/Vector3/GetRightVector` | Typed task adapter |
| `Unity/Vector3/GetSqrMagnitude` | Typed task adapter |
| `Unity/Vector3/GetUpVector` | Typed task adapter |
| `Unity/Vector3/GetVector2` | Typed task adapter |
| `Unity/Vector3/GetXYZ` | Priority 4 typed task adapter |
| `Unity/Vector3/Lerp` | Typed task adapter |
| `Unity/Vector3/MoveTowards` | Typed task adapter |
| `Unity/Vector3/Multiply` | Typed task adapter |
| `Unity/Vector3/Normalize` | Typed task adapter |
| `Unity/Vector3/Operator` | Typed task adapter |
| `Unity/Vector3/RotateTowards` | Typed task adapter |
| `Unity/Vector3/SetValue` | Typed task adapter |
| `Unity/Vector3/SetXYZ` | Typed task adapter |
