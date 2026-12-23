using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class BuildPlayerRagdoll
{
    public static string Main()
    {
        CharacterAnimationDefinition Definition = AssetDatabase.LoadAssetAtPath<CharacterAnimationDefinition>(
            "Assets/Art/ShadowAges/Definitions/Player.asset");
        var Wrapper = new GameObject("Player ragdoll preparation");
        var Template = new GameObject("Player");
        Type WizardType = AppDomain.CurrentDomain.GetAssemblies().SelectMany(Assembly => Assembly.GetTypes())
            .First(Candidate => Candidate.FullName == "UnityEditor.RagdollBuilder");
        object Wizard = Activator.CreateInstance(WizardType, true);
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        try
        {
            GameObject Model = ShadowCharacterAssets.PrepareModel(Definition, Wrapper.transform);
            Transform[] Bones = Model.GetComponentsInChildren<Transform>();
            var Assignments = new Dictionary<string, string>
            {
                { "pelvis", "pelvis" }, { "leftHips", "thigh_l" }, { "leftKnee", "calf_l" },
                { "leftFoot", "foot_l" }, { "rightHips", "thigh_r" }, { "rightKnee", "calf_r" },
                { "rightFoot", "foot_r" }, { "leftArm", "upperarm_l" }, { "leftElbow", "lowerarm_l" },
                { "rightArm", "upperarm_r" }, { "rightElbow", "lowerarm_r" },
                { "middleSpine", "spine_03" }, { "head", "head" }
            };
            foreach (var Assignment in Assignments)
            {
                WizardType.GetField(Assignment.Key, Members).SetValue(Wizard,
                    Bones.First(Bone => Bone.name == Assignment.Value));
            }
            WizardType.GetField("totalMass", Members).SetValue(Wizard, 25f);
            WizardType.GetField("strength", Members).SetValue(Wizard, 0f);
            WizardType.GetMethod("OnWizardUpdate", Members).Invoke(Wizard, null);
            WizardType.GetMethod("OnWizardCreate", Members).Invoke(Wizard, null);

            Rigidbody[] SourceBodies = Model.GetComponentsInChildren<Rigidbody>();
            var Copies = new Dictionary<Rigidbody, Rigidbody>();
            foreach (Rigidbody Source in SourceBodies)
            {
                var Bone = new GameObject(Array.IndexOf(Bones, Source.transform).ToString(CultureInfo.InvariantCulture));
                Bone.transform.SetParent(Template.transform, false);
                Bone.transform.SetPositionAndRotation(Source.position, Source.rotation);
                Rigidbody Body = Bone.AddComponent<Rigidbody>();
                EditorUtility.CopySerialized(Source, Body);
                Body.isKinematic = true;
                Body.linearDamping = 0.18f;
                Body.angularDamping = 0.75f;
                Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                Body.solverIterations = 12;
                Body.solverVelocityIterations = 4;
                Copies.Add(Source, Body);
                Vector3 Scale = Source.transform.lossyScale;
                foreach (Collider SourceCollider in Source.GetComponents<Collider>())
                {
                    Collider Copy = (Collider)Bone.AddComponent(SourceCollider.GetType());
                    EditorUtility.CopySerialized(SourceCollider, Copy);
                    if (Copy is CapsuleCollider Capsule)
                    {
                        Capsule.center = Vector3.Scale(Capsule.center, Scale);
                        Capsule.radius *= Mathf.Abs(Scale.x);
                        Capsule.height *= Mathf.Abs(Scale[Capsule.direction]);
                    }
                    else if (Copy is BoxCollider Box)
                    {
                        Box.center = Vector3.Scale(Box.center, Scale);
                        Box.size = Vector3.Scale(Box.size, Scale);
                    }
                    else if (Copy is SphereCollider Sphere)
                    {
                        Sphere.center = Vector3.Scale(Sphere.center, Scale);
                        Sphere.radius *= Mathf.Abs(Scale.x);
                    }
                }
            }
            foreach (var Pair in Copies)
            {
                if (Pair.Key.TryGetComponent(out CharacterJoint SourceJoint))
                {
                    CharacterJoint Joint = Pair.Value.gameObject.AddComponent<CharacterJoint>();
                    EditorUtility.CopySerialized(SourceJoint, Joint);
                    Joint.connectedBody = Copies[SourceJoint.connectedBody];
                    Joint.anchor = Vector3.Scale(SourceJoint.anchor, Pair.Key.transform.lossyScale);
                    Joint.enableProjection = true;
                    Joint.projectionDistance = 0.04f;
                    Joint.projectionAngle = 12f;
                    Joint.enablePreprocessing = false;
                }
            }
            string Path = "Assets/Resources/EnemyRagdolls/Player.prefab";
            PrefabUtility.SaveAsPrefabAsset(Template, Path);
            return Path + ": " + SourceBodies.Length + " bodies, " + Template.GetComponentsInChildren<CharacterJoint>().Length + " joints";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(Wrapper);
            UnityEngine.Object.DestroyImmediate(Template);
        }
    }
}
