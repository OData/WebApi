//-----------------------------------------------------------------------------
// <copyright file="DeltaTest.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

#if NETCORE
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.AspNet.OData.Builder;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.AspNet.OData.Test.Common;
using Microsoft.AspNet.OData.Test.Common.Models;
using Microsoft.OData.Edm;
using Xunit;
#else
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Formatting;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Web.Http;
using Microsoft.AspNet.OData.Builder;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.AspNet.OData.Formatter;
using Microsoft.AspNet.OData.Test.Abstraction;
using Microsoft.AspNet.OData.Test.Common;
using Microsoft.AspNet.OData.Test.Common.Models;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;
using ODataPath = Microsoft.AspNet.OData.Routing.ODataPath;
#endif

namespace Microsoft.AspNet.OData.Test
{
    public class DeltaTest
    {
        private readonly string testNameSpace = "Microsoft.AspNet.OData.Test";

        [Theory]
        [InlineData(false, "null")]
        [InlineData(true, "null")]
        [InlineData(false, "empty")]
        [InlineData(true, "empty")]
        [InlineData(false, "populated")]
        [InlineData(true, "populated")]
        [InlineData(false, "cleared")]
        [InlineData(true, "cleared")]
        [InlineData(false, "readded")]
        [InlineData(true, "readded")]
        [InlineData(false, "unrestricted")]
        [InlineData(true, "unrestricted")]
        [InlineData(false, "existing")]
        [InlineData(true, "existing")]
        public void ApplyNestedChanges_PreservesAnnotationContainerOnFreshChild(bool put, string mode)
        {
            var delta = new Delta<AnnotatedParent>();
            var child = new Delta<AnnotatedAddress>(typeof(AnnotatedAddress), null, null, true, typeof(AnnotatedAddress).GetProperty("InstanceAnnotations"));
            child.TrySetPropertyValue("City", "Incoming");
            child.TrySetPropertyValue("State", "Incoming state");
            IODataInstanceAnnotationContainer container = mode == "null" ? null : new ODataInstanceAnnotationContainer();
            if (container != null && mode != "empty")
            {
                container.AddResourceAnnotation("NS.Note", "Resource");
                container.AddPropertyAnnotation("City", "NS.Note", "Property");
            }

            Assert.True(child.TrySetPropertyValue("InstanceAnnotations", container));
            if (mode == "cleared" || mode == "readded")
            {
                Assert.True(child.TrySetPropertyValue("InstanceAnnotations", null));
                if (mode == "readded")
                {
                    Assert.True(child.TrySetPropertyValue("InstanceAnnotations", container));
                }
                else
                {
                    container = null;
                }
            }

            if (mode != "unrestricted")
            {
                child.UpdatableProperties.Remove("State");
            }

            delta.TrySetPropertyValue("Address", child);
            var existingContainer = new ODataInstanceAnnotationContainer();
            var existing = new AnnotatedAddress { City = "Old", State = "Existing", InstanceAnnotations = existingContainer };
            var target = new AnnotatedParent { Address = mode == "existing" ? existing : null };
            if (put)
            {
                delta.Put(target);
            }
            else
            {
                delta.Patch(target);
            }

            Assert.Equal("Incoming", target.Address.City);
            Assert.Equal(mode == "existing" ? "Existing" : mode == "unrestricted" ? "Incoming state" : null, target.Address.State);
            Assert.Same(mode == "existing" ? existingContainer : container, target.Address.InstanceAnnotations);
            Assert.Same(container, child.GetInstance().InstanceAnnotations);
            Assert.Equal("Incoming state", child.GetInstance().State);
            if (mode == "existing")
            {
                Assert.Same(existing, target.Address);
            }
            else if (mode == "unrestricted")
            {
                Assert.Same(child.GetInstance(), target.Address);
            }
            else
            {
                Assert.NotSame(child.GetInstance(), target.Address);
            }

            if (container != null && mode != "empty" && mode != "existing")
            {
                Assert.Equal("Resource", target.Address.InstanceAnnotations.GetResourceAnnotation("NS.Note"));
                Assert.Equal("Property", target.Address.InstanceAnnotations.GetPropertyAnnotation("City", "NS.Note"));
            }
        }

        [Theory]
        [InlineData(false, "base")]
        [InlineData(true, "base")]
        [InlineData(false, "derived")]
        [InlineData(true, "derived")]
        [InlineData(false, "null")]
        [InlineData(true, "null")]
        [InlineData(false, "complex")]
        [InlineData(true, "complex")]
        public void ApplyNestedChanges_PreservesExistingTargetTypeBehavior(bool put, string targetType)
        {
            var delta = new Delta<CustomerEntity>();
            IDelta address = targetType == "complex" ? (IDelta)new Delta<AddressEntity>(typeof(DerivedAddressEntity), null, null, isComplexType: true) : new Delta<DerivedAddressEntity>();
            Assert.True(address.TrySetPropertyValue("City", "Updated"));
            Assert.True(delta.TrySetPropertyValue("Address", address));
            AddressEntity existing = targetType == "null" ? null : targetType == "derived" ? new DerivedAddressEntity { City = "Existing" } : new AddressEntity { City = "Existing" };
            var original = new CustomerEntity { Address = existing };

            if (targetType == "base")
            {
                if (put)
                {
                    Assert.Throws<Microsoft.CSharp.RuntimeBinder.RuntimeBinderException>(() => delta.Put(original));
                }
                else
                {
                    Assert.Throws<Microsoft.CSharp.RuntimeBinder.RuntimeBinderException>(() => delta.Patch(original));
                }

                Assert.Same(existing, original.Address);
                Assert.Equal("Existing", original.Address.City);
            }
            else
            {
                if (put)
                {
                    delta.Put(original);
                }
                else
                {
                    delta.Patch(original);
                }

                Assert.IsType<DerivedAddressEntity>(original.Address);
                Assert.Equal("Updated", original.Address.City);
                if (targetType == "derived")
                {
                    Assert.Same(existing, original.Address);
                }
                else
                {
                    Assert.NotSame(existing, original.Address);
                }
            }
        }

        [Theory]
        [InlineData(false, false, "scalar")]
        [InlineData(true, false, "scalar")]
        [InlineData(false, true, "scalar")]
        [InlineData(true, true, "scalar")]
        [InlineData(false, false, "null")]
        [InlineData(true, false, "null")]
        [InlineData(false, true, "null")]
        [InlineData(true, true, "null")]
        [InlineData(false, false, "object")]
        [InlineData(true, false, "object")]
        [InlineData(false, true, "object")]
        [InlineData(true, true, "object")]
        [InlineData(false, false, "delta")]
        [InlineData(true, false, "delta")]
        [InlineData(false, true, "delta")]
        [InlineData(true, true, "delta")]
        [InlineData(false, false, "custom")]
        [InlineData(true, false, "custom")]
        [InlineData(false, true, "custom")]
        [InlineData(true, true, "custom")]
        [InlineData(false, false, "readd")]
        [InlineData(true, false, "readd")]
        [InlineData(false, true, "readd")]
        [InlineData(true, true, "readd")]
        public void ApplyDynamicChanges_HonorsBackingDictionaryReplacements(bool put, bool materializeParent, string replacement)
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var originalProfile = new Delta<DynamicValue>();
            Assert.True(originalProfile.TrySetPropertyValue("Allowed", "Obsolete"));
            Assert.True(originalProfile.TrySetPropertyValue("Blocked", "Obsolete"));
            Assert.True(delta.TrySetPropertyValue("Profile", originalProfile));
            var sibling = new Delta<DynamicValue>();
            Assert.True(sibling.TrySetPropertyValue("Allowed", "Sibling"));
            Assert.True(sibling.TrySetPropertyValue("Blocked", "Blocked"));
            sibling.UpdatableProperties.Remove("Blocked");
            Assert.True(delta.TrySetPropertyValue("Sibling", sibling));
            Assert.True(delta.TrySetPropertyValue("Neighbor", "Neighbor"));
            if (materializeParent)
            {
                delta.Patch(delta.GetInstance());
            }

            IDictionary<string, object> backing = delta.GetInstance().DynamicProperties;
            object replacementValue;
            Delta<DynamicValue> replacementDelta = null;
            if (replacement == "scalar")
            {
                replacementValue = "Replacement";
            }
            else if (replacement == "null")
            {
                replacementValue = null;
            }
            else if (replacement == "delta")
            {
                replacementDelta = new Delta<DynamicValue>();
                Assert.True(replacementDelta.TrySetPropertyValue("Allowed", "BuiltIn"));
                Assert.True(replacementDelta.TrySetPropertyValue("Blocked", "Filtered"));
                replacementDelta.UpdatableProperties.Remove("Blocked");
                replacementValue = replacementDelta;
            }
            else if (replacement == "custom")
            {
                var custom = new CompatibleDelta();
                Assert.True(custom.TrySetPropertyValue("Allowed", "Custom"));
                Assert.True(custom.TrySetPropertyValue("Other", "CustomOther"));
                replacementValue = custom;
            }
            else
            {
                replacementValue = new DynamicValue { Allowed = replacement == "readd" ? "Readded" : "Plain", Blocked = "PlainBlocked" };
            }

            if (replacement == "readd")
            {
                backing.Remove("Profile");
            }
            backing["Profile"] = replacementValue;
            var first = new DynamicOpenEntity();
            var second = new DynamicOpenEntity();

            if (put)
            {
                delta.Put(first);
                delta.Put(second);
            }
            else
            {
                delta.Patch(first);
                delta.Patch(second);
            }

            Assert.Equal("Neighbor", first.DynamicProperties["Neighbor"]);
            Assert.Equal("Neighbor", second.DynamicProperties["Neighbor"]);
            Assert.Equal("Sibling", Assert.IsType<DynamicValue>(first.DynamicProperties["Sibling"]).Allowed);
            Assert.Null(Assert.IsType<DynamicValue>(first.DynamicProperties["Sibling"]).Blocked);
            Assert.Equal("Sibling", Assert.IsType<DynamicValue>(second.DynamicProperties["Sibling"]).Allowed);
            Assert.Null(Assert.IsType<DynamicValue>(second.DynamicProperties["Sibling"]).Blocked);
            Assert.Equal("Obsolete", originalProfile.GetInstance().Allowed);
            Assert.Equal("Obsolete", originalProfile.GetInstance().Blocked);
            if (replacement == "scalar")
            {
                Assert.Equal("Replacement", first.DynamicProperties["Profile"]);
                Assert.Equal("Replacement", second.DynamicProperties["Profile"]);
            }
            else if (replacement == "null")
            {
                Assert.False(first.DynamicProperties.ContainsKey("Profile"));
                Assert.False(second.DynamicProperties.ContainsKey("Profile"));
            }
            else
            {
                DynamicValue firstProfile = Assert.IsType<DynamicValue>(first.DynamicProperties["Profile"]);
                DynamicValue secondProfile = Assert.IsType<DynamicValue>(second.DynamicProperties["Profile"]);
                Assert.Equal(replacement == "delta" ? "BuiltIn" : replacement == "custom" ? "Custom" : replacement == "readd" ? "Readded" : "Plain", firstProfile.Allowed);
                Assert.Equal(firstProfile.Allowed, secondProfile.Allowed);
                Assert.Equal(replacement == "object" || replacement == "readd" ? "PlainBlocked" : null, firstProfile.Blocked);
                Assert.Equal(replacement == "custom" ? "CustomOther" : null, firstProfile.Other);
                if (replacement == "object" || replacement == "readd")
                {
                    Assert.Same(replacementValue, firstProfile);
                    Assert.Same(replacementValue, secondProfile);
                }
            }

            if (replacementDelta != null)
            {
                delta.Patch(delta.GetInstance());
                replacementDelta.Clear();
                Assert.True(replacementDelta.TrySetPropertyValue("Allowed", "BuiltInCurrent"));
                var current = new DynamicOpenEntity();
                delta.Patch(current);
                DynamicValue currentProfile = Assert.IsType<DynamicValue>(current.DynamicProperties["Profile"]);
                Assert.Equal("BuiltInCurrent", currentProfile.Allowed);
                Assert.Null(currentProfile.Blocked);
            }
        }

        [Theory]
        [InlineData(false, false, "default")]
        [InlineData(true, false, "default")]
        [InlineData(false, true, "default")]
        [InlineData(true, true, "default")]
        [InlineData(false, false, "clear")]
        [InlineData(true, false, "clear")]
        [InlineData(false, true, "clear")]
        [InlineData(true, true, "clear")]
        [InlineData(false, false, "empty")]
        [InlineData(true, false, "empty")]
        [InlineData(false, true, "empty")]
        [InlineData(true, true, "empty")]
        public void ApplyDynamicChanges_AcceptsCompatibleCustomDelta(bool put, bool typed, string mode)
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            IDelta profile = typed ? (IDelta)new CompatibleTypedDelta() : new CompatibleDelta();
            Assert.True(profile.TrySetPropertyValue("Allowed", "Initial"));
            Assert.True(profile.TrySetPropertyValue("Blocked", "Blocked"));
            if (mode == "clear" || mode == "empty")
            {
                profile.Clear();
            }

            if (mode != "empty")
            {
                Assert.True(profile.TrySetPropertyValue("Allowed", "Allowed"));
                Assert.True(profile.TrySetPropertyValue("Other", null));
            }
            Assert.True(delta.TrySetPropertyValue("Profile", profile));
            Assert.True(delta.TrySetPropertyValue("Scalar", "Replacement"));
            Assert.True(delta.TrySetPropertyValue("Removed", null));
            var builtIn = new Delta<DynamicValue>();
            Assert.True(builtIn.TrySetPropertyValue("Allowed", "BuiltIn"));
            Assert.True(delta.TrySetPropertyValue("BuiltIn", builtIn));
            var original = new DynamicOpenEntity
            {
                DynamicProperties = new Dictionary<string, object>
                {
                    { "Removed", "Existing" },
                    { "Unrelated", "Retained" }
                }
            };

            if (put)
            {
                delta.Put(original);
            }
            else
            {
                delta.Patch(original);
            }

            var result = Assert.IsType<DynamicValue>(original.DynamicProperties["Profile"]);
            Assert.Equal(mode == "empty" ? null : "Allowed", result.Allowed);
            Assert.Equal(mode == "default" ? "Blocked" : null, result.Blocked);
            Assert.Null(result.Other);
            Assert.Equal("Replacement", original.DynamicProperties["Scalar"]);
            Assert.False(original.DynamicProperties.ContainsKey("Removed"));
            Assert.Equal("BuiltIn", Assert.IsType<DynamicValue>(original.DynamicProperties["BuiltIn"]).Allowed);
            Assert.Equal(!put, original.DynamicProperties.ContainsKey("Unrelated"));
        }

        [Fact]
        public void ApplyDynamicChanges_PreservesDeltaSubclassCopyChangedValues()
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var profile = new CustomCopyDelta();
            Assert.True(profile.TrySetPropertyValue("Allowed", "Framework"));
            Assert.True(delta.TrySetPropertyValue("Profile", profile));
            var original = new DynamicOpenEntity();

            delta.Patch(original);

            DynamicValue result = Assert.IsType<DynamicValue>(original.DynamicProperties["Profile"]);
            Assert.Equal("Custom", result.Allowed);
        }

        [Theory]
        [InlineData(false, "initial")]
        [InlineData(true, "initial")]
        [InlineData(false, "materialized")]
        [InlineData(true, "materialized")]
        [InlineData(false, "cleared")]
        [InlineData(true, "cleared")]
        [InlineData(false, "readded")]
        [InlineData(true, "readded")]
        public void ApplyDynamicChanges_InvokesSubclassCopyAfterMaterialization(bool put, string mode)
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var firstChild = new Delta<DynamicValue>();
            firstChild.TrySetPropertyValue("Allowed", "First");
            delta.TrySetPropertyValue("First", firstChild);
            var child = new CustomCopyDelta();
            child.TrySetPropertyValue("Allowed", "Incoming");
            delta.TrySetPropertyValue("Profile", child);
            delta.TrySetPropertyValue("Neighbor", "Kept");
            if (mode != "initial")
            {
                delta.Patch(delta.GetInstance());
            }
            if (mode == "cleared")
            {
                child.Clear();
            }
            else if (mode == "readded")
            {
                delta.TrySetPropertyValue("Profile", null);
                delta.TrySetPropertyValue("Profile", child);
            }
            child.TrySetPropertyValue("Allowed", "Later");
            var first = new DynamicOpenEntity();
            var second = new DynamicOpenEntity();

            if (put)
            {
                delta.Put(first);
            }
            else
            {
                delta.Patch(first);
            }
            Assert.Equal("Custom", Assert.IsType<DynamicValue>(first.DynamicProperties["Profile"]).Allowed);
            child.TrySetPropertyValue("Allowed", "LaterAgain");
            if (put)
            {
                delta.Put(second);
            }
            else
            {
                delta.Patch(second);
            }

            Assert.Equal("Custom", Assert.IsType<DynamicValue>(second.DynamicProperties["Profile"]).Allowed);
            Assert.Equal("First", Assert.IsType<DynamicValue>(first.DynamicProperties["First"]).Allowed);
            Assert.Equal("First", Assert.IsType<DynamicValue>(second.DynamicProperties["First"]).Allowed);
            Assert.Equal("Kept", second.DynamicProperties["Neighbor"]);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public void ApplyNestedChanges_PreservesUnfilteredSiblingInstances(bool put, bool existingParent, bool multipleFilteredBranches)
        {
            PropertyInfo rootDynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            PropertyInfo branchDynamicProperties = typeof(DynamicBranch).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, rootDynamicProperties);
            var restrictedBranch = new Delta<DynamicBranch>(typeof(DynamicBranch), null, branchDynamicProperties);
            var restrictedLeaf = new Delta<DynamicValue>();
            Assert.True(restrictedLeaf.TrySetPropertyValue("Allowed", "Restricted"));
            Assert.True(restrictedLeaf.TrySetPropertyValue("Blocked", "Blocked"));
            restrictedLeaf.UpdatableProperties.Remove("Blocked");
            Assert.True(restrictedBranch.TrySetPropertyValue("DeclaredLeaf", restrictedLeaf));
            var branchSafeLeaf = new EqualDelta<DynamicValue>(typeof(DynamicValue), null, null);
            Assert.True(branchSafeLeaf.TrySetPropertyValue("Allowed", "Sibling"));
            Assert.True(restrictedBranch.TrySetPropertyValue("SafeLeaf", branchSafeLeaf));
            Assert.True(delta.TrySetPropertyValue("DeclaredBranch", restrictedBranch));
            var safeBranch = new EqualDelta<DynamicBranch>(typeof(DynamicBranch), null, branchDynamicProperties);
            var safeLeaf = new Delta<DynamicValue>();
            Assert.True(safeLeaf.TrySetPropertyValue("Allowed", "Safe"));
            Assert.True(safeBranch.TrySetPropertyValue("DeclaredLeaf", safeLeaf));
            Assert.True(delta.TrySetPropertyValue("SafeBranch", safeBranch));
            EqualDelta<DynamicBranch> secondRestrictedBranch = null;
            if (multipleFilteredBranches)
            {
                secondRestrictedBranch = new EqualDelta<DynamicBranch>(typeof(DynamicBranch), null, branchDynamicProperties);
                var secondRestrictedLeaf = new Delta<DynamicValue>();
                Assert.True(secondRestrictedLeaf.TrySetPropertyValue("Allowed", "Second"));
                Assert.True(secondRestrictedLeaf.TrySetPropertyValue("Blocked", "Blocked"));
                secondRestrictedLeaf.UpdatableProperties.Remove("Blocked");
                Assert.True(secondRestrictedBranch.TrySetPropertyValue("DeclaredLeaf", secondRestrictedLeaf));
                Assert.True(delta.TrySetPropertyValue("SecondRestrictedBranch", secondRestrictedBranch));
            }

            var existingBranch = new DynamicBranch
            {
                DeclaredLeaf = new DynamicValue { Allowed = "Original", Blocked = "Retained" },
                DynamicProperties = new Dictionary<string, object>()
            };
            var original = new DynamicOpenEntity
            {
                DeclaredBranch = existingParent ? existingBranch : null,
                DynamicProperties = new Dictionary<string, object>()
            };

            if (put)
            {
                delta.Put(original);
            }
            else
            {
                delta.Patch(original);
            }

            Assert.Equal("Restricted", original.DeclaredBranch.DeclaredLeaf.Allowed);
            Assert.Equal(existingParent ? "Retained" : null, original.DeclaredBranch.DeclaredLeaf.Blocked);
            Assert.Equal(existingParent, ReferenceEquals(existingBranch, original.DeclaredBranch));
            Assert.Same(branchSafeLeaf.GetInstance(), original.DeclaredBranch.DynamicProperties["SafeLeaf"]);
            if (!existingParent)
            {
                Assert.NotSame(restrictedBranch.GetInstance(), original.DeclaredBranch);
                Assert.NotSame(restrictedLeaf.GetInstance(), original.DeclaredBranch.DeclaredLeaf);
            }

            var safeResult = Assert.IsType<DynamicBranch>(original.DynamicProperties["SafeBranch"]);
            Assert.Same(safeBranch.GetInstance(), safeResult);
            Assert.Same(safeLeaf.GetInstance(), safeResult.DeclaredLeaf);
            Assert.Equal("Safe", safeResult.DeclaredLeaf.Allowed);
            if (multipleFilteredBranches)
            {
                var secondRestrictedResult = Assert.IsType<DynamicBranch>(original.DynamicProperties["SecondRestrictedBranch"]);
                Assert.NotSame(secondRestrictedBranch.GetInstance(), secondRestrictedResult);
                Assert.Null(secondRestrictedResult.DeclaredLeaf.Blocked);
            }
        }

        [Fact]
        public void ApplyNestedChanges_ClassifiesABoundedDeepChain()
        {
            const int depth = 32;
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var root = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var current = root;
            var backingInstances = new List<DynamicOpenEntity>();
            var safeDynamicInstances = new List<DynamicValue>();
            for (int index = 0; index < depth; index++)
            {
                var safe = new Delta<DynamicValue>();
                Assert.True(safe.TrySetPropertyValue("Allowed", "Safe"));
                Assert.True(current.TrySetPropertyValue("Safe", safe));
                safeDynamicInstances.Add(safe.GetInstance());
                var next = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
                backingInstances.Add(next.GetInstance());
                Assert.True(current.TrySetPropertyValue("Next", next));
                current = next;
            }

            var leaf = new Delta<DynamicValue>();
            Assert.True(leaf.TrySetPropertyValue("Allowed", "Allowed"));
            Assert.True(leaf.TrySetPropertyValue("Blocked", "Blocked"));
            leaf.UpdatableProperties.Remove("Blocked");
            Assert.True(current.TrySetPropertyValue("Leaf", leaf));
            var original = new DynamicOpenEntity();
            root.Patch(original);

            DynamicOpenEntity result = original;
            for (int index = 0; index < depth; index++)
            {
                Assert.Same(safeDynamicInstances[index], result.DynamicProperties["Safe"]);
                result = Assert.IsType<DynamicOpenEntity>(result.DynamicProperties["Next"]);
                Assert.NotSame(backingInstances[index], result);
            }

            var leafResult = Assert.IsType<DynamicValue>(result.DynamicProperties["Leaf"]);
            Assert.Equal("Allowed", leafResult.Allowed);
            Assert.Null(leafResult.Blocked);

            var existingRoot = new ClassificationNode();
            var existingCurrent = existingRoot;
            var classifiedRoot = new Delta<ClassificationNode>();
            var classifiedCurrent = classifiedRoot;
            var existingNodes = new List<ClassificationNode>();
            var safeInstances = new List<ClassificationNode>();
            for (int index = 0; index < depth; index++)
            {
                var next = new Delta<ClassificationNode>();
                var safe = new Delta<ClassificationNode>();
                Assert.True(safe.TrySetPropertyValue("Value", index.ToString()));
                if (index == 0)
                {
                    safe.UpdatableProperties.Remove("Value");
                }

                Assert.True(classifiedCurrent.TrySetPropertyValue("Next", next));
                Assert.True(classifiedCurrent.TrySetPropertyValue("Safe", safe));
                var existingNext = new ClassificationNode();
                existingCurrent.Next = existingNext;
                existingNodes.Add(existingNext);
                safeInstances.Add(safe.GetInstance());
                existingCurrent = existingNext;
                classifiedCurrent = next;
            }

            var classifiedLeaf = new Delta<DynamicValue>();
            Assert.True(classifiedLeaf.TrySetPropertyValue("Allowed", "Allowed"));
            Assert.True(classifiedLeaf.TrySetPropertyValue("Blocked", "Blocked"));
            classifiedLeaf.UpdatableProperties.Remove("Blocked");
            Assert.True(classifiedCurrent.TrySetPropertyValue("Leaf", classifiedLeaf));
            classifiedRoot.Patch(existingRoot);

            ClassificationNode classifiedResult = existingRoot;
            for (int index = 0; index < depth; index++)
            {
                Assert.Same(existingNodes[index], classifiedResult.Next);
                if (index == 0)
                {
                    Assert.NotSame(safeInstances[index], classifiedResult.Safe);
                    Assert.Null(classifiedResult.Safe.Value);
                }
                else
                {
                    Assert.Same(safeInstances[index], classifiedResult.Safe);
                }
                classifiedResult = classifiedResult.Next;
            }

            Assert.Equal("Allowed", classifiedResult.Leaf.Allowed);
            Assert.Null(classifiedResult.Leaf.Blocked);
        }

        [Theory]
        [InlineData(false, true, "remove")]
        [InlineData(true, true, "remove")]
        [InlineData(false, false, "remove")]
        [InlineData(true, false, "remove")]
        [InlineData(false, true, "clear")]
        [InlineData(true, true, "clear")]
        [InlineData(false, false, "clear")]
        [InlineData(true, false, "clear")]
        [InlineData(false, true, "multiple")]
        [InlineData(true, true, "multiple")]
        [InlineData(false, true, "readd")]
        [InlineData(true, true, "readd")]
        [InlineData(false, true, "default")]
        [InlineData(true, true, "default")]
        public void ApplyNestedChanges_HonorsCurrentChildProperties(bool put, bool nullChild, string mode)
        {
            var original = new CustomerEntity { FirstName = "Original", Address = nullChild ? null : new AddressEntity { City = "Redmond", State = "OR", ZipCode = 1 } };
            var delta = new Delta<CustomerEntity>();
            var address = new Delta<AddressEntity>();
            Assert.True(delta.TrySetPropertyValue("FirstName", "Updated"));
            Assert.True(address.TrySetPropertyValue("City", "Sammamish"));
            Assert.True(address.TrySetPropertyValue("State", "WA"));
            Assert.True(address.TrySetPropertyValue("ZipCode", 98074));
            Assert.True(delta.TrySetPropertyValue("Address", address));
            if (mode == "clear")
            {
                address.UpdatableProperties.Clear();
            }
            else if (mode != "default")
            {
                address.UpdatableProperties.Remove("City");
                if (mode == "multiple")
                {
                    address.UpdatableProperties.Remove("State");
                }
                else if (mode == "readd")
                {
                    address.UpdatableProperties.Add("City");
                }
            }

            if (put)
            {
                delta.Put(original);
            }
            else
            {
                delta.Patch(original);
            }

            bool copyCity = mode == "default" || mode == "readd";
            Assert.Equal("Updated", original.FirstName);
            Assert.NotNull(original.Address);
            Assert.Equal(copyCity ? "Sammamish" : nullChild ? null : "Redmond", original.Address.City);
            Assert.Equal(mode == "clear" || mode == "multiple" ? nullChild ? null : "OR" : "WA", original.Address.State);
            Assert.Equal(mode == "clear" ? nullChild ? 0 : 1 : 98074, original.Address.ZipCode);
            Assert.Equal("Sammamish", address.GetInstance().City);
            if (nullChild && copyCity)
            {
                Assert.Same(address.GetInstance(), original.Address);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ApplyNestedChanges_PreservesValuesForReaddedNames(bool put)
        {
            var delta = new Delta<CustomerEntity>();
            var address = new Delta<AddressEntity>();
            address.TrySetPropertyValue("City", "Sammamish");
            address.TrySetPropertyValue("State", null);
            delta.TrySetPropertyValue("Address", address);
            address.UpdatableProperties.Remove("City");
            var first = new CustomerEntity();
            var second = new CustomerEntity();

            if (put)
            {
                delta.Put(first);
            }
            else
            {
                delta.Patch(first);
            }

            address.UpdatableProperties.Add("City");
            if (put)
            {
                delta.Put(second);
            }
            else
            {
                delta.Patch(second);
            }

            Assert.Null(first.Address.City);
            Assert.Null(first.Address.State);
            Assert.Equal("Sammamish", second.Address.City);
            Assert.Null(second.Address.State);
            Assert.NotSame(first.Address, second.Address);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ApplyNestedChanges_ExaminesDescendantsBeforeReusingAnInstance(bool put)
        {
            var delta = new Delta<DeepCompanyEntity>();
            var department = new Delta<DeepDepartmentEntity>();
            var location = new Delta<DeepLocationEntity>();
            location.TrySetPropertyValue("City", "Bellevue");
            location.TrySetPropertyValue("Building", "Building 42");
            department.TrySetPropertyValue("Location", location);
            delta.TrySetPropertyValue("Department", department);
            var first = new DeepCompanyEntity();
            delta.Patch(first);
            location.UpdatableProperties.Remove("Building");
            var second = new DeepCompanyEntity();

            if (put)
            {
                delta.Put(second);
            }
            else
            {
                delta.Patch(second);
            }

            Assert.Equal("Bellevue", second.Department.Location.City);
            Assert.Null(second.Department.Location.Building);
            Assert.Equal("Building 42", first.Department.Location.Building);
            Assert.Equal("Building 42", location.GetInstance().Building);
            Assert.NotSame(first.Department, second.Department);
            Assert.NotSame(first.Department.Location, second.Department.Location);
        }

        [Fact]
        public void ApplyNestedChanges_ExaminesDynamicDescendantsBeforeReusingAnInstance()
        {
            Type dynamicType = typeof(AddressWithDynamicContainer);
            PropertyInfo dynamicDictionaryPropertyInfo = dynamicType.GetProperty("Dynamics");
            var delta = new Delta<DynamicCompanyEntity>();
            var address = new Delta<AddressWithDynamicContainer>(
                dynamicType, null, dynamicDictionaryPropertyInfo);
            var location = new Delta<DeepLocationEntity>();
            location.TrySetPropertyValue("City", "Bellevue");
            location.TrySetPropertyValue("Building", "Building 42");
            address.TrySetPropertyValue("Location", location);
            delta.TrySetPropertyValue("Address", address);
            var first = new DynamicCompanyEntity();
            delta.Patch(first);
            location.UpdatableProperties.Remove("Building");
            var second = new DynamicCompanyEntity();

            delta.Patch(second);

            var secondLocation = Assert.IsType<DeepLocationEntity>(second.Address.Dynamics["Location"]);
            Assert.Equal("Bellevue", secondLocation.City);
            Assert.Null(secondLocation.Building);
            Assert.Equal("Building 42", ((DeepLocationEntity)first.Address.Dynamics["Location"]).Building);
            Assert.Equal("Building 42", location.GetInstance().Building);
            Assert.NotSame(first.Address, second.Address);
            Assert.NotSame(first.Address.Dynamics["Location"], secondLocation);
        }

        [Theory]
        [InlineData(false, "remove")]
        [InlineData(true, "remove")]
        [InlineData(false, "clear")]
        [InlineData(true, "clear")]
        [InlineData(false, "multiple")]
        [InlineData(true, "multiple")]
        [InlineData(false, "readd")]
        [InlineData(true, "readd")]
        [InlineData(false, "null")]
        [InlineData(true, "null")]
        [InlineData(false, "default")]
        [InlineData(true, "default")]
        public void ApplyDynamicChanges_HonorsCurrentChildProperties(bool put, string mode)
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var profile = new Delta<DynamicValue>();
            Assert.True(profile.TrySetPropertyValue("Allowed", mode == "null" ? null : "Allowed"));
            Assert.True(profile.TrySetPropertyValue("Blocked", "Blocked"));
            Assert.True(profile.TrySetPropertyValue("Other", "Other"));
            Assert.True(delta.TrySetPropertyValue("Profile", profile));
            Assert.True(delta.TrySetPropertyValue("Neighbor", "Neighbor"));
            if (mode == "clear")
            {
                profile.UpdatableProperties.Clear();
            }
            else if (mode != "default" && mode != "null")
            {
                profile.UpdatableProperties.Remove("Blocked");
                if (mode == "multiple")
                {
                    profile.UpdatableProperties.Remove("Other");
                }
                else if (mode == "readd")
                {
                    profile.UpdatableProperties.Add("Blocked");
                }
            }

            var original = new DynamicOpenEntity { DynamicProperties = new Dictionary<string, object> { { "Unrelated", "Retained" } } };
            if (put)
            {
                delta.Put(original);
            }
            else
            {
                delta.Patch(original);
            }

            var result = Assert.IsType<DynamicValue>(original.DynamicProperties["Profile"]);
            Assert.Equal(mode == "null" || mode == "clear" ? null : "Allowed", result.Allowed);
            Assert.Equal(mode == "default" || mode == "readd" || mode == "null" ? "Blocked" : null, result.Blocked);
            Assert.Equal(mode == "clear" || mode == "multiple" ? null : "Other", result.Other);
            Assert.Equal("Neighbor", original.DynamicProperties["Neighbor"]);
            Assert.Equal(!put, original.DynamicProperties.ContainsKey("Unrelated"));
            Assert.Equal("Blocked", profile.GetInstance().Blocked);
            if (mode == "default" || mode == "null" || mode == "readd")
            {
                Assert.Same(profile.GetInstance(), result);
            }
            else
            {
                Assert.NotSame(profile.GetInstance(), result);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ApplyNestedChanges_PreservesExistingDeclaredChildAfterClear(bool put, bool useBackingInstance)
        {
            var delta = new Delta<CustomerEntity>();
            var child = new Delta<AddressEntity>();
            Assert.True(child.TrySetPropertyValue("City", "Initial"));
            Assert.True(child.TrySetPropertyValue("State", "Retained"));
            Assert.True(delta.TrySetPropertyValue("Address", child));
            delta.Patch(delta.GetInstance());
            CustomerEntity target = useBackingInstance ? delta.GetInstance() : new CustomerEntity { Address = new AddressEntity { City = "Initial", State = "Retained" } };
            AddressEntity existing = target.Address;
            child.Clear();
            Assert.True(child.TrySetPropertyValue("City", "Current"));

            if (put)
            {
                delta.Put(target);
            }
            else
            {
                delta.Patch(target);
            }

            Assert.Same(existing, target.Address);
            Assert.Equal("Current", target.Address.City);
            Assert.Equal("Retained", target.Address.State);
            Assert.NotSame(child.GetInstance(), target.Address);
            Assert.Null(child.GetInstance().State);
        }

        [Fact]
        public void ApplyDynamicChanges_ClassifiesDirectDeltaReplacementAfterNonDeltaValue()
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var root = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var parent = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var replacement = new Delta<DynamicValue>();
            Assert.True(parent.TrySetPropertyValue("Profile", 42));
            Assert.True(replacement.TrySetPropertyValue("Allowed", "Current"));
            Assert.True(replacement.TrySetPropertyValue("Blocked", "Filtered"));
            replacement.UpdatableProperties.Remove("Blocked");
            parent.GetInstance().DynamicProperties["Profile"] = replacement;
            Assert.True(root.TrySetPropertyValue("Parent", parent));
            var original = new DynamicOpenEntity();

            root.Patch(original);

            var result = Assert.IsType<DynamicOpenEntity>(original.DynamicProperties["Parent"]);
            var profile = Assert.IsType<DynamicValue>(result.DynamicProperties["Profile"]);
            Assert.Equal("Current", profile.Allowed);
            Assert.Null(profile.Blocked);
            Assert.NotSame(parent.GetInstance(), result);
            Assert.NotSame(replacement.GetInstance(), profile);
        }

        [Theory]
        [InlineData(false, false, "no-clear")]
        [InlineData(true, false, "no-clear")]
        [InlineData(false, true, "no-clear")]
        [InlineData(true, true, "no-clear")]
        [InlineData(false, false, "empty")]
        [InlineData(true, false, "empty")]
        [InlineData(false, true, "empty")]
        [InlineData(true, true, "empty")]
        [InlineData(false, false, "single")]
        [InlineData(true, false, "single")]
        [InlineData(false, true, "single")]
        [InlineData(true, true, "single")]
        [InlineData(false, false, "multiple")]
        [InlineData(true, false, "multiple")]
        [InlineData(false, true, "multiple")]
        [InlineData(true, true, "multiple")]
        [InlineData(false, false, "repeated")]
        [InlineData(true, false, "repeated")]
        [InlineData(false, true, "repeated")]
        [InlineData(true, true, "repeated")]
        public void ApplyDynamicChanges_UsesCurrentChildAfterClear(bool put, bool twoChildren, string mode)
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var first = new Delta<DynamicValue>();
            Assert.True(first.TrySetPropertyValue("Allowed", "FirstInitial"));
            Assert.True(first.TrySetPropertyValue("Blocked", "FirstBlocked"));
            Assert.True(delta.TrySetPropertyValue("First", first));
            Delta<DynamicValue> second = null;
            if (twoChildren)
            {
                second = new Delta<DynamicValue>();
                Assert.True(second.TrySetPropertyValue("Allowed", "SecondInitial"));
                Assert.True(second.TrySetPropertyValue("Blocked", "SecondBlocked"));
                Assert.True(delta.TrySetPropertyValue("Second", second));
            }

            Assert.True(delta.TrySetPropertyValue("Neighbor", "Updated"));
            if (put)
            {
                delta.Put(delta.GetInstance());
            }
            else
            {
                delta.Patch(delta.GetInstance());
            }

            DynamicValue firstBeforeClear = first.GetInstance();
            DynamicValue secondBeforeClear = twoChildren ? second.GetInstance() : null;
            if (mode == "no-clear")
            {
                Assert.True(first.TrySetPropertyValue("Allowed", "FirstCurrent"));
                if (twoChildren)
                {
                    Assert.True(second.TrySetPropertyValue("Allowed", "SecondCurrent"));
                }
            }
            else
            {
                first.Clear();
                if (twoChildren)
                {
                    second.Clear();
                }

                if (mode != "empty")
                {
                    Assert.True(first.TrySetPropertyValue("Allowed", mode == "repeated" ? "FirstObsolete" : "FirstCurrent"));
                    if (twoChildren)
                    {
                        Assert.True(second.TrySetPropertyValue("Allowed", mode == "repeated" ? "SecondObsolete" : "SecondCurrent"));
                    }
                }

                if (mode == "multiple")
                {
                    Assert.True(first.TrySetPropertyValue("Other", "FirstOther"));
                    if (twoChildren)
                    {
                        Assert.True(second.TrySetPropertyValue("Other", "SecondOther"));
                    }
                }
                else if (mode == "repeated")
                {
                    first.Clear();
                    Assert.True(first.TrySetPropertyValue("Allowed", "FirstCurrent"));
                    Assert.True(first.TrySetPropertyValue("Other", "FirstOther"));
                    if (twoChildren)
                    {
                        second.Clear();
                        Assert.True(second.TrySetPropertyValue("Allowed", "SecondCurrent"));
                        Assert.True(second.TrySetPropertyValue("Other", "SecondOther"));
                    }
                }
            }

            var firstTarget = new DynamicOpenEntity { DynamicProperties = new Dictionary<string, object> { { "ExistingNeighbor", "Retained" } } };
            if (put)
            {
                delta.Put(firstTarget);
            }
            else
            {
                delta.Patch(firstTarget);
            }

            var secondTarget = new DynamicOpenEntity { DynamicProperties = new Dictionary<string, object> { { "ExistingNeighbor", "Retained" } } };
            if (put)
            {
                delta.Put(secondTarget);
            }
            else
            {
                delta.Patch(secondTarget);
            }

            DynamicValue firstResult = Assert.IsType<DynamicValue>(firstTarget.DynamicProperties["First"]);
            DynamicValue repeatedFirstResult = Assert.IsType<DynamicValue>(secondTarget.DynamicProperties["First"]);
            Assert.Equal(mode == "empty" ? null : "FirstCurrent", firstResult.Allowed);
            Assert.Equal(mode == "no-clear" ? "FirstBlocked" : null, firstResult.Blocked);
            Assert.Equal(mode == "multiple" || mode == "repeated" ? "FirstOther" : null, firstResult.Other);
            Assert.Same(first.GetInstance(), firstResult);
            Assert.Same(firstResult, repeatedFirstResult);
            Assert.Equal(mode == "no-clear" ? "FirstCurrent" : "FirstInitial", firstBeforeClear.Allowed);
            Assert.Equal("Updated", firstTarget.DynamicProperties["Neighbor"]);
            Assert.Equal("Updated", secondTarget.DynamicProperties["Neighbor"]);
            Assert.Equal(!put, firstTarget.DynamicProperties.ContainsKey("ExistingNeighbor"));
            Assert.Equal(!put, secondTarget.DynamicProperties.ContainsKey("ExistingNeighbor"));
            if (mode == "no-clear")
            {
                Assert.Same(firstBeforeClear, firstResult);
            }
            else
            {
                Assert.NotSame(firstBeforeClear, firstResult);
            }

            if (twoChildren)
            {
                DynamicValue secondResult = Assert.IsType<DynamicValue>(firstTarget.DynamicProperties["Second"]);
                DynamicValue repeatedSecondResult = Assert.IsType<DynamicValue>(secondTarget.DynamicProperties["Second"]);
                Assert.Equal(mode == "empty" ? null : "SecondCurrent", secondResult.Allowed);
                Assert.Equal(mode == "no-clear" ? "SecondBlocked" : null, secondResult.Blocked);
                Assert.Equal(mode == "multiple" || mode == "repeated" ? "SecondOther" : null, secondResult.Other);
                Assert.Same(second.GetInstance(), secondResult);
                Assert.Same(secondResult, repeatedSecondResult);
                Assert.Equal(mode == "no-clear" ? "SecondCurrent" : "SecondInitial", secondBeforeClear.Allowed);
                if (mode == "no-clear")
                {
                    Assert.Same(secondBeforeClear, secondResult);
                }
                else
                {
                    Assert.NotSame(secondBeforeClear, secondResult);
                }
            }
            else
            {
                Assert.False(firstTarget.DynamicProperties.ContainsKey("Second"));
                Assert.False(secondTarget.DynamicProperties.ContainsKey("Second"));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ApplyDynamicChanges_RemovesNullValuesAndPreservesScalarValues(bool put)
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            Assert.True(delta.TrySetPropertyValue("Profile", null));
            Assert.True(delta.TrySetPropertyValue("Neighbor", "Updated"));
            var original = new DynamicOpenEntity
            {
                DynamicProperties = new Dictionary<string, object>
                {
                    { "Profile", new DynamicValue { Allowed = "Existing" } },
                    { "Neighbor", "Original" },
                    { "Unrelated", "Retained" }
                }
            };

            if (put)
            {
                delta.Put(original);
            }
            else
            {
                delta.Patch(original);
            }

            Assert.False(original.DynamicProperties.ContainsKey("Profile"));
            Assert.Equal("Updated", original.DynamicProperties["Neighbor"]);
            Assert.Equal(!put, original.DynamicProperties.ContainsKey("Unrelated"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ApplyDynamicChanges_ExaminesMixedDescendantsBeforeReusingInstances(bool put)
        {
            PropertyInfo rootDynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            PropertyInfo branchDynamicProperties = typeof(DynamicBranch).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, rootDynamicProperties);
            var declaredBranch = new Delta<DynamicBranch>(typeof(DynamicBranch), null, branchDynamicProperties);
            var dynamicLeaf = new Delta<DynamicValue>();
            Assert.True(dynamicLeaf.TrySetPropertyValue("Allowed", "Allowed"));
            Assert.True(dynamicLeaf.TrySetPropertyValue("Blocked", "Blocked"));
            Assert.True(declaredBranch.TrySetPropertyValue("DynamicLeaf", dynamicLeaf));
            Assert.True(delta.TrySetPropertyValue("DeclaredBranch", declaredBranch));
            var dynamicBranch = new Delta<DynamicBranch>(typeof(DynamicBranch), null, branchDynamicProperties);
            var declaredLeaf = new Delta<DynamicValue>();
            Assert.True(declaredLeaf.TrySetPropertyValue("Allowed", "Allowed"));
            Assert.True(declaredLeaf.TrySetPropertyValue("Blocked", "Blocked"));
            Assert.True(dynamicBranch.TrySetPropertyValue("DeclaredLeaf", declaredLeaf));
            Assert.True(delta.TrySetPropertyValue("DynamicBranch", dynamicBranch));
            var first = new DynamicOpenEntity();
            delta.Patch(first);
            dynamicLeaf.UpdatableProperties.Remove("Blocked");
            declaredLeaf.UpdatableProperties.Remove("Blocked");
            var second = new DynamicOpenEntity();

            if (put)
            {
                delta.Put(second);
            }
            else
            {
                delta.Patch(second);
            }

            var firstDynamicLeaf = Assert.IsType<DynamicValue>(first.DeclaredBranch.DynamicProperties["DynamicLeaf"]);
            var secondDynamicLeaf = Assert.IsType<DynamicValue>(second.DeclaredBranch.DynamicProperties["DynamicLeaf"]);
            var firstDynamicBranch = Assert.IsType<DynamicBranch>(first.DynamicProperties["DynamicBranch"]);
            var secondDynamicBranch = Assert.IsType<DynamicBranch>(second.DynamicProperties["DynamicBranch"]);
            Assert.Equal("Blocked", firstDynamicLeaf.Blocked);
            Assert.Null(secondDynamicLeaf.Blocked);
            Assert.Equal("Allowed", secondDynamicLeaf.Allowed);
            Assert.Equal("Blocked", firstDynamicBranch.DeclaredLeaf.Blocked);
            Assert.Null(secondDynamicBranch.DeclaredLeaf.Blocked);
            Assert.Equal("Allowed", secondDynamicBranch.DeclaredLeaf.Allowed);
            Assert.NotSame(first.DeclaredBranch, second.DeclaredBranch);
            Assert.NotSame(firstDynamicLeaf, secondDynamicLeaf);
            Assert.NotSame(firstDynamicBranch, secondDynamicBranch);
            Assert.NotSame(firstDynamicBranch.DeclaredLeaf, secondDynamicBranch.DeclaredLeaf);
        }

        [Fact]
        public void ApplyDynamicChanges_HonorsDeepSelectionsAfterUnrestrictedReuse()
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var levelOne = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var levelTwo = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var leaf = new Delta<DynamicValue>();
            Assert.True(leaf.TrySetPropertyValue("Allowed", "Allowed"));
            Assert.True(leaf.TrySetPropertyValue("Blocked", "Blocked"));
            Assert.True(leaf.TrySetPropertyValue("Other", "Other"));
            Assert.True(levelTwo.TrySetPropertyValue("Leaf", leaf));
            Assert.True(levelOne.TrySetPropertyValue("LevelTwo", levelTwo));
            Assert.True(delta.TrySetPropertyValue("LevelOne", levelOne));
            var first = new DynamicOpenEntity();

            delta.Patch(first);

            var firstLevelOne = Assert.IsType<DynamicOpenEntity>(first.DynamicProperties["LevelOne"]);
            var firstLevelTwo = Assert.IsType<DynamicOpenEntity>(firstLevelOne.DynamicProperties["LevelTwo"]);
            var firstLeaf = Assert.IsType<DynamicValue>(firstLevelTwo.DynamicProperties["Leaf"]);
            Assert.Same(levelOne.GetInstance(), firstLevelOne);
            Assert.Same(levelTwo.GetInstance(), firstLevelTwo);
            Assert.Same(leaf.GetInstance(), firstLeaf);
            leaf.UpdatableProperties.Remove("Blocked");
            var second = new DynamicOpenEntity();

            delta.Patch(second);

            var secondLevelOne = Assert.IsType<DynamicOpenEntity>(second.DynamicProperties["LevelOne"]);
            var secondLevelTwo = Assert.IsType<DynamicOpenEntity>(secondLevelOne.DynamicProperties["LevelTwo"]);
            var secondLeaf = Assert.IsType<DynamicValue>(secondLevelTwo.DynamicProperties["Leaf"]);
            Assert.Equal("Allowed", secondLeaf.Allowed);
            Assert.Null(secondLeaf.Blocked);
            Assert.Equal("Other", secondLeaf.Other);
            Assert.Equal("Blocked", firstLeaf.Blocked);
            Assert.Equal("Blocked", leaf.GetInstance().Blocked);
            Assert.NotSame(firstLevelOne, secondLevelOne);
            Assert.NotSame(firstLevelTwo, secondLevelTwo);
            Assert.NotSame(firstLeaf, secondLeaf);
            leaf.UpdatableProperties.Add("Blocked");
            var third = new DynamicOpenEntity();

            delta.Patch(third);

            var thirdLevelOne = Assert.IsType<DynamicOpenEntity>(third.DynamicProperties["LevelOne"]);
            var thirdLevelTwo = Assert.IsType<DynamicOpenEntity>(thirdLevelOne.DynamicProperties["LevelTwo"]);
            var thirdLeaf = Assert.IsType<DynamicValue>(thirdLevelTwo.DynamicProperties["Leaf"]);
            Assert.Same(firstLevelOne, thirdLevelOne);
            Assert.Same(firstLevelTwo, thirdLevelTwo);
            Assert.Same(firstLeaf, thirdLeaf);
            Assert.Equal("Allowed", thirdLeaf.Allowed);
            Assert.Equal("Blocked", thirdLeaf.Blocked);
            Assert.Equal("Other", thirdLeaf.Other);
            Assert.Equal("Blocked", leaf.GetInstance().Blocked);
        }

        [Fact]
        public void ApplyDynamicChanges_ReplacingTrackedDeltaDoesNotRestoreItsValue()
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var profile = new Delta<DynamicValue>();
            Assert.True(profile.TrySetPropertyValue("Allowed", "Obsolete"));
            Assert.True(delta.TrySetPropertyValue("Profile", profile));
            var trackedTarget = new DynamicOpenEntity();

            delta.Patch(trackedTarget);

            Assert.Same(profile.GetInstance(), trackedTarget.DynamicProperties["Profile"]);
            Assert.True(delta.TrySetPropertyValue("Profile", "Replacement"));
            var scalarTarget = new DynamicOpenEntity();

            delta.Patch(scalarTarget);

            Assert.Equal("Replacement", scalarTarget.DynamicProperties["Profile"]);
            Assert.True(delta.TrySetPropertyValue("Profile", null));
            var nullTarget = new DynamicOpenEntity { DynamicProperties = new Dictionary<string, object> { { "Profile", "Existing" } } };

            delta.Patch(nullTarget);

            Assert.False(nullTarget.DynamicProperties.ContainsKey("Profile"));
            Assert.Equal("Obsolete", profile.GetInstance().Allowed);
        }

        [Fact]
        public void ClearDynamicChanges_DoesNotRestorePreviouslyTrackedDelta()
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var profile = new Delta<DynamicValue>();
            Assert.True(profile.TrySetPropertyValue("Allowed", "Obsolete"));
            Assert.True(delta.TrySetPropertyValue("Profile", profile));
            var trackedTarget = new DynamicOpenEntity();

            delta.Patch(trackedTarget);
            Assert.Same(profile.GetInstance(), trackedTarget.DynamicProperties["Profile"]);
            delta.Clear();
            Assert.True(delta.TrySetPropertyValue("Profile", "Replacement"));
            var target = new DynamicOpenEntity();
            delta.Patch(target);

            Assert.Equal("Replacement", target.DynamicProperties["Profile"]);
            Assert.Equal("Obsolete", profile.GetInstance().Allowed);
        }

        [Fact]
        public void PatchDynamicChanges_WithNoValuesPreservesTheTargetDictionary()
        {
            PropertyInfo dynamicProperties = typeof(DynamicOpenEntity).GetProperty("DynamicProperties");
            var delta = new Delta<DynamicOpenEntity>(typeof(DynamicOpenEntity), null, dynamicProperties);
            var original = new DynamicOpenEntity { DynamicProperties = new Dictionary<string, object> { { "Unrelated", "Retained" } } };

            delta.Patch(original);

            Assert.Equal("Retained", original.DynamicProperties["Unrelated"]);
        }

        [Fact]
        public void ApplyNestedChanges_PreservesTheDerivedChildType()
        {
            var delta = new Delta<CustomerEntity>();
            var address = new Delta<AddressEntity>(typeof(DerivedAddressEntity));
            address.TrySetPropertyValue("City", "Sammamish");
            address.TrySetPropertyValue("Region", "Northwest");
            address.UpdatableProperties.Remove("City");
            delta.TrySetPropertyValue("Address", address);
            var original = new CustomerEntity();

            delta.Patch(original);

            var result = Assert.IsType<DerivedAddressEntity>(original.Address);
            Assert.Null(result.City);
            Assert.Equal("Northwest", result.Region);
        }

        [Fact]
        public void Ctor_ThrowsArgumentNull_StructuralType()
        {
            ExceptionAssert.ThrowsArgumentNull(() => new Delta<Base>(structuralType: null), "structuralType");
        }

        [Fact]
        public void Ctor_ThrowsInvalidOperation_If_EntityType_IsNotAssignable_To_TEntityType()
        {
            ExceptionAssert.Throws<InvalidOperationException>(
                () => new Delta<Derived>(typeof(AnotherDerived)),
                $"The actual entity type '{testNameSpace}.DeltaTest+AnotherDerived' is not assignable to the expected type '{testNameSpace}.DeltaTest+Derived'.");
        }

        [Fact]
        public void Can_Declare_A_Delta_Of_An_AbstractClass()
        {
            Delta<AbstractBase> abstractDelta = null;
            Assert.Null(abstractDelta);
        }

        public static IEnumerable<object[]> DeltaModelPropertyNamesData
        {
            get
            {
                MethodInfo getDefaultValue = typeof(DeltaTest).GetMethod("GetDefaultValue");

                IEnumerable<object[]> defaultValues = typeof(DeltaModel).GetProperties().Select(p => new[] { p.Name, getDefaultValue.MakeGenericMethod(p.PropertyType).Invoke(obj: null, parameters: null) });
                return defaultValues.Concat(new object[][]
                {
                    new object[] { "StringProperty" , "42" },
                    new object[] { "ComplexModelProperty", new ComplexModel { ComplexIntProperty = 42, ComplexNullableIntProperty = null } },
                    new object[] { "CollectionProperty", new Collection<int> { 1, 2, 3 }}
                });
            }
        }

        [Fact]
        public void TryGetPropertyValue_ThrowsArgumentNull_original()
        {
            // Arrange & Act
            Delta<Base> delta = new Delta<Base>();
            ExceptionAssert.ThrowsArgumentNull(() => delta.TryGetPropertyValue(null, out _), "name");
        }

        [Fact]
        public void TryGetNestedPropertyValue_ThrowsArgumentNull_original()
        {
            // Arrange & Act
            Delta<Base> delta = new Delta<Base>();
            ExceptionAssert.ThrowsArgumentNull(() => delta.TryGetNestedPropertyValue(null, out _), "name");
        }

        [Fact]
        public void TryGetPropertyType_ThrowsArgumentNull_original()
        {
            // Arrange & Act
            Delta<Base> delta = new Delta<Base>();
            ExceptionAssert.ThrowsArgumentNull(() => delta.TryGetPropertyType(null, out _), "name");
        }

        [Theory]
        [MemberData(nameof(DeltaModelPropertyNamesData))]
        public void RoundTrip_Properties(string propertyName, object value)
        {
            Delta<DeltaModel> delta = new Delta<DeltaModel>();

            Assert.True(delta.TryGetPropertyType(propertyName, out _));

            Assert.True(delta.TrySetPropertyValue(propertyName, value));

            object retrievedValue;
            delta.TryGetPropertyValue(propertyName, out retrievedValue);
            Assert.Equal(value, retrievedValue);
        }

        [Fact]
        public void RoundTrip_Properties_InDynamicContainer()
        {
            // Arrange
            Type dynamicType = typeof(AddressWithDynamicContainer);
            PropertyInfo dynamicDictionaryPropertyinfo = dynamicType.GetProperty("Dynamics");
            Delta<AddressWithDynamicContainer> delta = new Delta<AddressWithDynamicContainer>(
                dynamicType, null, dynamicDictionaryPropertyinfo);

            // Act & Assert
            string propertyName = "DynamicPropertyName";
            Assert.False(delta.TryGetPropertyType(propertyName, out _));

            // Act & Assert
            object value = 42;
            Assert.True(delta.TrySetPropertyValue(propertyName, value));

            // Act & Assert
            object retrievedValue;
            delta.TryGetPropertyValue(propertyName, out retrievedValue);
            Assert.Equal(value, retrievedValue);
        }

        [Fact]
        public void TrySetPropertyValue_ThrowsArgumentNull_name()
        {
            // Arrange & Act
            Delta<CustomerEntity> delta = new Delta<CustomerEntity>();
            ExceptionAssert.ThrowsArgumentNull(() => delta.TrySetPropertyValue(null, "Invalid"), "name");
        }

        [Fact]
        public void TrySetPropertyValue_ThrowsInvalidOperation_IfDynamicContainerWithoutSetter()
        {
            // Arrange
            Type dynamicType = typeof(AddressWithDynamicContainer);
            PropertyInfo dynamicDictionaryPropertyinfo = dynamicType.GetProperty("NonSetDynamics");
            Delta<AddressWithDynamicContainer> delta = new Delta<AddressWithDynamicContainer>(
                dynamicType, null, dynamicDictionaryPropertyinfo);

            // Act
            Action test = () => delta.TrySetPropertyValue("AnyDynamicName", 42);

            // Assert
            ExceptionAssert.Throws<InvalidOperationException>(test,
                $"The dynamic dictionary property 'NonSetDynamics' of type '{testNameSpace}.DeltaTest+AddressWithDynamicContainer' cannot be set. The dynamic property dictionary must have a setter.");
        }

        [Fact]
        public void CanGetChangedPropertyNames()
        {
            dynamic delta = new Delta<AddressEntity>();
            IDelta idelta = delta as IDelta;
            // modify in the way we expect the formatter too.
            idelta.TrySetPropertyValue("City", "Sammamish");
            Assert.Single(idelta.GetChangedPropertyNames());
            Assert.Equal("City", idelta.GetChangedPropertyNames().Single());
            Assert.Equal(4, idelta.GetUnchangedPropertyNames().Count());

            // read the property back
            object city;
            Assert.True(idelta.TryGetPropertyValue("City", out city));
            Assert.Equal("Sammamish", city);

            // modify the way people will through custom code
            delta.StreetAddress = "23213 NE 15th Ct";
            string[] mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Equal(2, mods.Length);
            Assert.Contains("StreetAddress", mods);
            Assert.Contains("City", mods);
            Assert.Equal("23213 NE 15th Ct", delta.StreetAddress);
            Assert.Equal(3, idelta.GetUnchangedPropertyNames().Count());
        }

        [Fact]
        public void CanGetChangedNestedPropertyNames()
        {
            dynamic deltaCustomer = new Delta<CustomerEntity>();
            IDelta ideltaCustomer = deltaCustomer as IDelta;

            AddressEntity Address = new AddressEntity
            {
                ID = 42,
                StreetAddress = "23213 NE 15th Ct",
                City = "Sammamish",
                State = "WA",
                ZipCode = 98074
            };

            // modify in the way we expect the formatter too.
            ideltaCustomer.TrySetPropertyValue("Address", Address);
            Assert.Single(ideltaCustomer.GetChangedPropertyNames());
            Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
            Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

            // read the property back
            Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out object address));
            Assert.Equal(Address, address);

            // read the instance
            CustomerEntity instance = deltaCustomer.GetInstance();
            Assert.Equal(Address, instance.Address);
        }

        [Fact]
        public void CanGetChangedNestedDeltaPropertyNames()
        {
            dynamic deltaCustomer = new Delta<CustomerEntity>();
            IDelta ideltaCustomer = deltaCustomer as IDelta;

            dynamic deltaAddress = new Delta<AddressEntity>();
            IDelta ideltaAddress = deltaAddress as IDelta;

            // modify
            ideltaAddress.TrySetPropertyValue("City", "Sammamish");
            ideltaAddress.TrySetPropertyValue("StreetAddress", "23213 NE 15th Ct");
            Assert.Equal(3, ideltaAddress.GetUnchangedPropertyNames().Count());
            string[] mods = ideltaAddress.GetChangedPropertyNames().ToArray();
            Assert.Equal(2, mods.Length);
            Assert.Contains("StreetAddress", mods);
            Assert.Contains("City", mods);
            Assert.Equal("23213 NE 15th Ct", deltaAddress.StreetAddress);
            Assert.Equal("Sammamish", deltaAddress.City);

            // read the property back
            Assert.True(ideltaAddress.TryGetPropertyValue("City", out object city));
            Assert.Equal("Sammamish", city);
            Assert.True(ideltaAddress.TryGetPropertyValue("StreetAddress", out object streetAddress));
            Assert.Equal("23213 NE 15th Ct", streetAddress);

            // modify the nested property
            ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress);
            Assert.Single(ideltaCustomer.GetChangedPropertyNames());
            Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
            Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

            // read the nested property back using legacy API
            Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out dynamic deltaAddressEntity));
            Assert.IsAssignableFrom<AddressEntity>(deltaAddressEntity);
            AddressEntity addressEntity = deltaAddressEntity as AddressEntity;
            Assert.Equal("23213 NE 15th Ct", addressEntity.StreetAddress);
            Assert.Equal("Sammamish", addressEntity.City);

            // read the nested property back using nested API
            Assert.True(deltaCustomer.TryGetNestedPropertyValue("Address", out dynamic deltaNestedAddress));
            Assert.IsAssignableFrom<IDelta>(deltaNestedAddress);
            IDelta ideltaNestedAddress = deltaNestedAddress as IDelta;
            Assert.Equal(3, ideltaNestedAddress.GetUnchangedPropertyNames().Count());
            mods = ideltaNestedAddress.GetChangedPropertyNames().ToArray();
            Assert.Equal(2, mods.Length);
            Assert.Contains("StreetAddress", mods);
            Assert.Contains("City", mods);
            Assert.Equal("23213 NE 15th Ct", deltaNestedAddress.StreetAddress);
            Assert.Equal("Sammamish", deltaNestedAddress.City);

            // read the property back
            Assert.True(ideltaNestedAddress.TryGetPropertyValue("City", out object nestedCity));
            Assert.Equal("Sammamish", nestedCity);
            Assert.True(ideltaNestedAddress.TryGetPropertyValue("StreetAddress", out object nestedStreetAddress));
            Assert.Equal("23213 NE 15th Ct", nestedStreetAddress);

            // read the type
            Assert.True(ideltaCustomer.TryGetPropertyType("Address", out Type nestedType));
            Assert.Equal(typeof(AddressEntity), nestedType);

            // read the instance
            dynamic nestedInstance = deltaNestedAddress.GetInstance();
            Assert.IsAssignableFrom<AddressEntity>(nestedInstance);
            Assert.Equal("Sammamish", nestedInstance.City);
            Assert.Equal("23213 NE 15th Ct", nestedInstance.StreetAddress);
        }

        [Fact]
        public void CannotGetChangedNestedDeltaPropertyNames()
        {
            dynamic deltaCustomer = new Delta<CustomerEntity>();
            IDelta ideltaCustomer = deltaCustomer as IDelta;

            AddressEntity address = new AddressEntity();

            // modify
            address.City = "Sammamish";
            address.StreetAddress = "23213 NE 15th Ct";

            // modify the nested property
            ideltaCustomer.TrySetPropertyValue("Address", address);
            Assert.Single(ideltaCustomer.GetChangedPropertyNames());
            Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
            Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

            // read the not nested property back using legacy API
            Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out dynamic deltaAddressEntity));
            Assert.IsAssignableFrom<AddressEntity>(deltaAddressEntity);
            AddressEntity addressEntity = deltaAddressEntity as AddressEntity;
            Assert.Equal("23213 NE 15th Ct", addressEntity.StreetAddress);
            Assert.Equal("Sammamish", addressEntity.City);

            // read the not nested property back using nested API
            Assert.False(deltaCustomer.TryGetNestedPropertyValue("Address", out dynamic deltaNestedAddress));
        }

        [Fact]
        public void CanGetChangedPropertyNamesButOnlyUpdatable()
        {
            dynamic delta = new Delta<AddressEntity>();
            IDelta idelta = delta as IDelta;
            // modify in the way we expect the formatter too.
            idelta.TrySetPropertyValue("City", "Sammamish");
            Assert.Single(idelta.GetChangedPropertyNames());
            Assert.Equal("City", idelta.GetChangedPropertyNames().Single());
            Assert.Equal(4, idelta.GetUnchangedPropertyNames().Count());

            // read the property back
            object city;
            Assert.True(idelta.TryGetPropertyValue("City", out city));
            Assert.Equal("Sammamish", city);

            // limit updatable properties
            delta.UpdatableProperties.Clear();
            delta.UpdatableProperties.Add("City");
            delta.UpdatableProperties.Add("StreetAddress");

            // modify the way people will through custom code
            delta.StreetAddress = "23213 NE 15th Ct";
            string[] mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Equal(2, mods.Length);
            Assert.Contains("StreetAddress", mods);
            Assert.Contains("City", mods);
            Assert.Equal("23213 NE 15th Ct", delta.StreetAddress);
            Assert.Empty(idelta.GetUnchangedPropertyNames());

            // try to modify an un-updatable property
            idelta.TrySetPropertyValue("State", "IA");
            mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Equal(2, mods.Length);
            Assert.Contains("StreetAddress", mods);
            Assert.Contains("City", mods);
            Assert.Null(delta.State);
            Assert.Empty(idelta.GetUnchangedPropertyNames());

            // limit a property that has been updated
            delta.UpdatableProperties.Remove("StreetAddress");
            mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Single(mods);
            Assert.Contains("City", mods);
            Assert.Null(delta.State);
            Assert.Empty(idelta.GetUnchangedPropertyNames());

            // enable a property that has not been updated
            delta.UpdatableProperties.Add("State");
            mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Single(mods);
            Assert.Contains("City", mods);
            Assert.Null(delta.State);
            Assert.Single(idelta.GetUnchangedPropertyNames());
            Assert.Equal("State", idelta.GetUnchangedPropertyNames().Single());

            // enable a property that doesn't exist
            delta.UpdatableProperties.Add("Bogus");
            mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Single(mods);
            Assert.Contains("City", mods);
            Assert.Null(delta.State);
            Assert.Single(idelta.GetUnchangedPropertyNames());
            Assert.Equal("State", idelta.GetUnchangedPropertyNames().Single());

            // set a property that doesn't exist
            Assert.False(delta.TrySetPropertyValue("Bogus", "Bad"));
            mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Single(mods);
            Assert.Contains("City", mods);
            Assert.Null(delta.State);
            Assert.Single(idelta.GetUnchangedPropertyNames());
            Assert.Equal("State", idelta.GetUnchangedPropertyNames().Single());
        }

        [Fact]
        public void CanReadUnmodifiedDefaultValuesFromDelta()
        {
            dynamic patch = new Delta<AddressEntity>();
            Assert.Equal(0, patch.ID);
            Assert.Null(patch.City);
            Assert.Null(patch.State);
            Assert.Null(patch.StreetAddress);
            Assert.Equal(0, patch.ZipCode);
        }

        [Fact]
        public void CannotSetNestedDeltaPropertyBadName()
        {
            dynamic deltaCustomer = new Delta<CustomerEntity>();
            IDelta ideltaCustomer = deltaCustomer as IDelta;

            dynamic deltaAddress = new Delta<AddressEntity>();
            IDelta ideltaAddress = deltaAddress as IDelta;

            // Nested Delta with bad name
            Assert.False(ideltaCustomer.TrySetPropertyValue("Bogus", ideltaAddress));

            // Nested Delta with good name, but not updatable
            deltaCustomer.UpdatableProperties.Clear();
            Assert.False(ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress));
        }

        [Fact]
        public void CannotSetNestedDeltaPropertyNameTwice()
        {
            dynamic deltaCustomer = new Delta<CustomerEntity>();
            IDelta ideltaCustomer = deltaCustomer as IDelta;

            dynamic deltaAddress = new Delta<AddressEntity>();
            IDelta ideltaAddress = deltaAddress as IDelta;

            // modify the nested property
            ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress);
            Assert.Single(ideltaCustomer.GetChangedPropertyNames());
            Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
            Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

            // modify again
            Assert.False(ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress));
        }

        [Fact]
        public void CanPatch()
        {
            AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

            dynamic delta = new Delta<AddressEntity>();
            delta.City = "Sammamish";
            delta.StreetAddress = "23213 NE 15th Ct";

            delta.Patch(original);
            // unchanged
            Assert.Equal(1, original.ID);
            Assert.Equal(98074, original.ZipCode);
            Assert.Equal("WA", original.State);
            // changed
            Assert.Equal("Sammamish", original.City);
            Assert.Equal("23213 NE 15th Ct", original.StreetAddress);
        }

        [Fact]
        public void CanPatch_ReturnsCorrectly()
        {
            AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

            dynamic delta = new Delta<AddressEntity>();
            delta.City = "Sammamish";
            delta.StreetAddress = "23213 NE 15th Ct";

            var neworiginal = delta.Patch(original);
            // unchanged
            Assert.True(original == neworiginal);
            Assert.Equal(1, original.ID);
            Assert.Equal(98074, original.ZipCode);
            Assert.Equal("WA", original.State);
            // changed
            Assert.Equal("Sammamish", original.City);
            Assert.Equal("23213 NE 15th Ct", original.StreetAddress);
        }

        [Fact]
        public void CanPatch_OpenType()
        {
            // Arrange
            SimpleOpenAddress address = new SimpleOpenAddress
            {
                City = "City",
                Street = "Street",
                Properties = new Dictionary<string, object>
                {
                    { "IntProp", 9 },
                    { "ListProp", new List<int> {1, 2, 3} }
                }
            };

            PropertyInfo propertyInfo = typeof(SimpleOpenAddress).GetProperty("Properties");
            Delta<SimpleOpenAddress> delta = new Delta<SimpleOpenAddress>(typeof(SimpleOpenAddress), null, propertyInfo);
            delta.TrySetPropertyValue("City", "ChangedCity");
            delta.TrySetPropertyValue("IntProp", 1);

            // Act
            delta.Patch(address);

            // Assert
            // unchanged
            Assert.Equal("Street", address.Street);
            Assert.Equal(new List<int> { 1, 2, 3 }, address.Properties["ListProp"]);

            // changed
            Assert.Equal("ChangedCity", address.City);
            Assert.Equal(1, address.Properties["IntProp"]);
        }

        [Fact]
        public void CanPatchNestedProperty()
        {
            AddressEntity originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
            CustomerEntity originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaAddress.StreetAddress = "23213 NE 15th Ct";

            deltaCustomer.Address = deltaAddress;

            deltaCustomer.Patch(originalCustomer);
            // unchanged
            Assert.Equal(7, originalCustomer.ID);
            Assert.Equal("Bob", originalCustomer.FirstName);
            Assert.Equal("Smith", originalCustomer.LastName);
            Assert.Equal(1, originalCustomer.Address.ID);
            Assert.Equal(98074, originalCustomer.Address.ZipCode);
            Assert.Equal("WA", originalCustomer.Address.State);
            // changed
            Assert.Equal("Sammamish", originalCustomer.Address.City);
            Assert.Equal("23213 NE 15th Ct", originalCustomer.Address.StreetAddress);
        }

        [Fact]
        public void CanPatchNestedPropertyNullOriginal()
        {
            AddressEntity originalAddress = null;
            CustomerEntity originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaAddress.StreetAddress = "23213 NE 15th Ct";

            deltaCustomer.Address = deltaAddress;

            deltaCustomer.Patch(originalCustomer);
            // unchanged
            Assert.Equal(7, originalCustomer.ID);
            Assert.Equal("Bob", originalCustomer.FirstName);
            Assert.Equal("Smith", originalCustomer.LastName);
            Assert.Equal(0, originalCustomer.Address.ID);
            Assert.Equal(0, originalCustomer.Address.ZipCode);
            Assert.Null(originalCustomer.Address.State);
            // changed
            Assert.Equal("Sammamish", originalCustomer.Address.City);
            Assert.Equal("23213 NE 15th Ct", originalCustomer.Address.StreetAddress);
        }

        [Fact]
        public void GetChangedPropertyNames_ExcludesNestedResource_WhenRemovedFromUpdatableProperties()
        {
            // Arrange
            dynamic deltaCustomer = new Delta<CustomerEntity>();
            IDelta ideltaCustomer = deltaCustomer as IDelta;
            deltaCustomer.FirstName = "Alice";

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaCustomer.Address = deltaAddress;

            // both the scalar and the nested resource are initially reported as changed
            Assert.Contains("FirstName", ideltaCustomer.GetChangedPropertyNames());
            Assert.Contains("Address", ideltaCustomer.GetChangedPropertyNames());

            // Act - remove the nested property from the updatable allow-list
            deltaCustomer.UpdatableProperties.Remove("Address");

            // Assert - the nested resource name is now excluded (previously it was concatenated
            // unconditionally, bypassing the allow-list)
            Assert.Contains("FirstName", ideltaCustomer.GetChangedPropertyNames());
            Assert.DoesNotContain("Address", ideltaCustomer.GetChangedPropertyNames());
        }

        [Fact]
        public void Patch_DoesNotCopyNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
        {
            // Arrange
            var originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
            var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();
            deltaCustomer.FirstName = "Alice";

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaAddress.StreetAddress = "23213 NE 15th Ct";
            deltaCustomer.Address = deltaAddress;

            deltaCustomer.UpdatableProperties.Remove("Address");

            // Act
            deltaCustomer.Patch(originalCustomer);

            // Assert - the nested resource is left exactly as it was
            Assert.Same(originalAddress, originalCustomer.Address);
            Assert.Equal(1, originalCustomer.Address.ID);
            Assert.Equal("Redmond", originalCustomer.Address.City);
            Assert.Equal("WA", originalCustomer.Address.State);
            Assert.Equal("21110 NE 44th St", originalCustomer.Address.StreetAddress);
            Assert.Equal(98074, originalCustomer.Address.ZipCode);

            // Assert - properties still in the list are applied
            Assert.Equal("Alice", originalCustomer.FirstName);
            Assert.Equal("Smith", originalCustomer.LastName);
        }

        [Fact]
        public void Patch_DoesNotSetNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties_AndOriginalIsNull()
        {
            // Arrange
            var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = null };

            dynamic deltaCustomer = new Delta<CustomerEntity>();

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaAddress.StreetAddress = "23213 NE 15th Ct";
            deltaCustomer.Address = deltaAddress;

            deltaCustomer.UpdatableProperties.Remove("Address");

            // Act
            deltaCustomer.Patch(originalCustomer);

            // Assert - the nested resource is not created
            Assert.Null(originalCustomer.Address);
        }

        [Fact]
        public void Patch_DoesNotCopyNestedResource_WhenUpdatablePropertiesCleared()
        {
            // Arrange
            var originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
            var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();
            deltaCustomer.FirstName = "Alice";
            deltaCustomer.LastName = "Johnson";

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaCustomer.Address = deltaAddress;

            deltaCustomer.UpdatableProperties.Clear();

            // Act
            deltaCustomer.Patch(originalCustomer);

            // Assert - nothing is copied
            Assert.Same(originalAddress, originalCustomer.Address);
            Assert.Equal("Redmond", originalCustomer.Address.City);
            Assert.Equal("Bob", originalCustomer.FirstName);
            Assert.Equal("Smith", originalCustomer.LastName);
        }

        [Fact]
        public void Patch_CopiesNestedResource_WhenNestedPropertyReAddedToUpdatableProperties()
        {
            // Arrange
            var originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
            var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaAddress.StreetAddress = "23213 NE 15th Ct";
            deltaCustomer.Address = deltaAddress;

            deltaCustomer.UpdatableProperties.Remove("Address");
            deltaCustomer.UpdatableProperties.Add("Address");

            // Act
            deltaCustomer.Patch(originalCustomer);

            // Assert - changed nested values are copied (no over-restriction)
            Assert.Equal("Sammamish", originalCustomer.Address.City);
            Assert.Equal("23213 NE 15th Ct", originalCustomer.Address.StreetAddress);
            // unchanged nested values stay
            Assert.Equal("WA", originalCustomer.Address.State);
            Assert.Equal(98074, originalCustomer.Address.ZipCode);
        }

        [Fact]
        public void Patch_CopiesOnlyNestedResource_WhenUpdatablePropertiesLimitedToNestedProperty()
        {
            // Arrange
            var originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
            var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();
            deltaCustomer.FirstName = "Alice";

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaCustomer.Address = deltaAddress;

            deltaCustomer.UpdatableProperties.Clear();
            deltaCustomer.UpdatableProperties.Add("Address");

            // Act
            deltaCustomer.Patch(originalCustomer);

            // Assert - the nested resource is copied
            Assert.Equal("Sammamish", originalCustomer.Address.City);
            // Assert - the scalar property left out of the list is not copied
            Assert.Equal("Bob", originalCustomer.FirstName);
        }

        [Fact]
        public void Put_DoesNotCopyNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
        {
            // Arrange
            var originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
            var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

            dynamic deltaCustomer = new Delta<CustomerEntity>();
            deltaCustomer.FirstName = "Alice";

            dynamic deltaAddress = new Delta<AddressEntity>();
            deltaAddress.City = "Sammamish";
            deltaCustomer.Address = deltaAddress;

            deltaCustomer.UpdatableProperties.Remove("Address");

            // Act
            deltaCustomer.Put(originalCustomer);

            // Assert - the nested resource is left unchanged
            Assert.Same(originalAddress, originalCustomer.Address);
            Assert.Equal("Redmond", originalCustomer.Address.City);
        }

        [Fact]
        public void TestDelta_IgnoresUnmapped()
        {
            //Arrange
            var delta = new Delta<NewCustomerUnmapped>();

            //Act
            var properties = delta.GetUnchangedPropertyNames().ToList();

            //Assert
            Assert.Equal(3, properties.Count);
            Assert.Equal("Id", properties.First());
            Assert.Equal("City", properties[1]);
            Assert.Equal("State", properties[2]);
        }

        [Fact]
        public void TestDelta_IgnoredMember()
        {
            //Arrange
            var delta = new Delta<NewCustomerDataContract>();

            //Act
            var properties = delta.GetUnchangedPropertyNames().ToList();

            //Assert
            Assert.Equal(2, properties.Count);
            Assert.Equal("Name", properties[0]);
            Assert.Equal("Street", properties[1]);
        }

        [Fact]
        public void CanPut_OpenType()
        {
            // Arrange
            SimpleOpenAddress address = new SimpleOpenAddress
            {
                City = "City",
                Street = "Street",
                Properties = new Dictionary<string, object>
                {
                    { "IntProp", 9 },
                    { "ListProp", new List<int> {1, 2, 3} }
                }
            };

            PropertyInfo propertyInfo = typeof(SimpleOpenAddress).GetProperty("Properties");
            Delta<SimpleOpenAddress> delta = new Delta<SimpleOpenAddress>(typeof(SimpleOpenAddress), null, propertyInfo);
            delta.TrySetPropertyValue("City", "ChangedCity");
            delta.TrySetPropertyValue("IntProp", 1);

            // Act
            delta.Put(address);

            // Assert
            Assert.Equal("ChangedCity", address.City);
            Assert.Null(address.Street);
            Assert.Equal(1, address.Properties["IntProp"]);
            Assert.False(address.Properties.ContainsKey("ListProp"));
        }

        [Fact]
        public void CopyUnchangedValues_ThrowsArgumentNull_original()
        {
            // Arrange & Act
            Delta<Base> delta = new Delta<Base>();
            ExceptionAssert.ThrowsArgumentNull(() => delta.CopyUnchangedValues(null), "original");
        }

        [Fact]
        public void CopyChangedValues_ThrowsArgumentNull_original()
        {
            // Arrange & Act
            Delta<Base> delta = new Delta<Base>();
            ExceptionAssert.ThrowsArgumentNull(() => delta.CopyChangedValues(null), "original");
        }

        [Fact]
        public void CanCopyUnchangedValues()
        {
            AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

            dynamic delta = new Delta<AddressEntity>();
            delta.City = "Sammamish";
            delta.StreetAddress = "23213 NE 15th Ct";
            Delta<AddressEntity> idelta = delta as Delta<AddressEntity>;
            idelta.CopyUnchangedValues(original);
            // unchanged values have been reset to defaults
            Assert.Equal(0, original.ID);
            Assert.Equal(0, original.ZipCode);
            Assert.Null(original.State);
            // changed values have been left unmodified
            Assert.Equal("Redmond", original.City);
            Assert.Equal("21110 NE 44th St", original.StreetAddress);
        }

        [Fact]
        public void CanPut()
        {
            AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

            dynamic delta = new Delta<AddressEntity>();
            delta.City = "Sammamish";
            delta.StreetAddress = "23213 NE 15th Ct";
            Delta<AddressEntity> idelta = delta as Delta<AddressEntity>;
            idelta.Put(original);

            // unchanged values have been reset to defaults
            Assert.Equal(0, original.ID);
            Assert.Equal(0, original.ZipCode);
            Assert.Null(original.State);
            // changed values have been updated to values in delta
            Assert.Equal("Sammamish", original.City);
            Assert.Equal("23213 NE 15th Ct", original.StreetAddress);
        }

        [Fact]
        public void CanClear()
        {
            dynamic delta = new Delta<AddressEntity>();
            delta.StreetAddress = "Test";
            IDelta idelta = delta as IDelta;
            Assert.Single(idelta.GetChangedPropertyNames());
            idelta.Clear();
            Assert.Empty(idelta.GetChangedPropertyNames());
        }

        [Fact]
        public void CanCreateDeltaOfDerivedTypes()
        {
            Delta<Base> delta = new Delta<Base>(typeof(Derived));
            Assert.IsType<Derived>(delta.GetInstance());
        }

        [Fact]
        public void CanChangeDerivedClassProperties()
        {
            // Arrange
            dynamic delta = new Delta<Base>(typeof(Derived));

            // Act
            delta.DerivedInt = 10;

            // Assert
            Assert.Equal(delta.GetChangedPropertyNames(), new[] { "DerivedInt" });
        }

        [Fact]
        public void Patch_Patches_DerivedTypeProperties()
        {
            // Arrange
            dynamic delta = new Delta<Base>(typeof(Derived));
            delta.DerivedInt = 42;
            Derived derived = new Derived();

            // Act
            delta.Patch(derived);

            // Assert
            Assert.Equal(42, derived.DerivedInt);
            Assert.Equal(0, derived.BaseInt);
            Assert.Null(derived.BaseString);
            Assert.Null(derived.DerivedString);
        }

        [Fact]
        public void Put_Clears_DerivedTypeProperties()
        {
            // Arrange
            dynamic delta = new Delta<Base>(typeof(Derived));
            delta.DerivedInt = 24;
            Derived derived = new Derived { BaseInt = 42, DerivedInt = 0, BaseString = "42", DerivedString = "42" };

            // Act
            delta.Put(derived);

            // Assert
            Assert.Equal(24, derived.DerivedInt);
            Assert.Equal(0, derived.BaseInt);
            Assert.Null(derived.BaseString);
            Assert.Null(derived.DerivedString);
        }

        [Fact]
        public void Put_DoesNotClear_PropertiesNotOnEntityType()
        {
            // Arrange
            dynamic delta = new Delta<Base>(typeof(Derived));
            delta.DerivedInt = 24;
            DerivedDerived derived = new DerivedDerived { BaseInt = 42, DerivedInt = 0, BaseString = "42", DerivedString = "42", DerivedDerivedInt = 42, DerivedDerivedString = "42" };

            // Act
            delta.Put(derived);

            // Assert
            Assert.Equal("42", derived.DerivedDerivedString);
            Assert.Equal(42, derived.DerivedDerivedInt);
        }

        [Fact]
        public void Put_DoesNotClear_NonUpdatableProperties()
        {
            // Arrange
            string expectedString = "hello, world";
            int expectedInt = 24;
            Delta<Base> delta = new Delta<Base>(typeof(Base), new[] { "BaseInt" });
            delta.TrySetPropertyValue("BaseInt", expectedInt);

            Base entity = new Base { BaseInt = 42, BaseString = expectedString };

            // Act
            delta.Put(entity);

            // Assert
            Assert.Equal(expectedInt, entity.BaseInt);
            Assert.Equal(expectedString, entity.BaseString);
        }

        [Fact]
        public void Put_DoesNotClear_ChangedNonUpdatableProperties()
        {
            // Arrange
            string expectedString = "hello, world";
            int expectedInt = 24;
            Delta<Base> delta = new Delta<Base>(typeof(Base));
            delta.TrySetPropertyValue("BaseInt", expectedInt);
            delta.UpdatableProperties.Clear();
            delta.UpdatableProperties.Add("BaseInt");

            Base entity = new Base { BaseInt = 42, BaseString = expectedString };

            // Act
            delta.Put(entity);

            // Assert
            Assert.Equal(expectedInt, entity.BaseInt);
            Assert.Equal(expectedString, entity.BaseString);
        }

        [Fact]
        public void Patch_DoesNotSet_ChangedUpdatableProperties()
        {
            AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

            dynamic delta = new Delta<AddressEntity>();
            delta.City = "Sammamish";
            delta.StreetAddress = "23213 NE 15th Ct";

            IDelta idelta = delta as IDelta;
            string[] mods = idelta.GetChangedPropertyNames().ToArray();
            Assert.Equal(2, mods.Length);
            Assert.Contains("StreetAddress", mods);
            Assert.Contains("City", mods);

            delta.UpdatableProperties.Clear();
            delta.UpdatableProperties.Add("City");

            delta.Patch(original);
            // unchanged
            Assert.Equal(1, original.ID);
            Assert.Equal("WA", original.State);
            Assert.Equal("21110 NE 44th St", original.StreetAddress);
            Assert.Equal(98074, original.ZipCode);
            // changed
            Assert.Equal("Sammamish", original.City);

            Assert.Equal(delta.GetChangedPropertyNames(), new[] { "City" });
        }

        [Fact]
        public void Patch_ClearsAndAddsTo_CollectionPropertiesWithNoSetter()
        {
            // Arrange
            dynamic delta = new Delta<DeltaModelWithCollection>();
            delta.CollectionPropertyWithoutSet = new[] { 1, 2, 3 };
            DeltaModelWithCollection model = new DeltaModelWithCollection { CollectionPropertyWithoutSet = { 42 } };

            // Act
            delta.Patch(model);

            // Assert
            Assert.Equal(new[] { 1, 2, 3 }, model.CollectionPropertyWithoutSet);
        }

        [Fact]
        public void Delta_Fails_IfCollectionPropertyDoesNotHaveSetAndHasNullValue()
        {
            // Arrange
            dynamic delta = new Delta<InvalidDeltaModel>();

            // Act & Assert
            ExceptionAssert.Throws<SerializationException>(
                () => delta.CollectionPropertyWithoutSetAndNullValue = new[] { "1" },
                $"The property 'CollectionPropertyWithoutSetAndNullValue' on type '{testNameSpace}.DeltaTest+InvalidD" +
                "eltaModel' returned a null value. The input stream contains collection items which cannot be added if " +
                "the instance is null.");
        }

        [Fact]
        public void Delta_Fails_IfCollectionPropertyDoesNotHaveSetAndClear()
        {
            // Arrange
            dynamic delta = new Delta<InvalidDeltaModel>();

            // Act & Assert
            ExceptionAssert.Throws<SerializationException>(
                () => delta.CollectionPropertyWithoutSetAndClear = new[] { "1" },
                "The type 'System.Int32[]' of the property 'CollectionPropertyWithoutSetAndClear' on type " +
                $"'{testNameSpace}.DeltaTest+InvalidDeltaModel' does not have a Clear method. Consider using a collection type" +
                " that does have a Clear method, such as IList<T> or ICollection<T>.");
        }

        [Fact]
        public void Patch_UnRelatedType_Throws_Argument()
        {
            // Arrange
            Delta<Base> delta = new Delta<Base>(typeof(Derived));
            AnotherDerived unrelatedEntity = new AnotherDerived();

            // Act & Assert
            ExceptionAssert.ThrowsArgument(
                () => delta.Patch(unrelatedEntity),
                "original",
                $"Cannot use Delta of type '{testNameSpace}.DeltaTest+Derived' on an entity of type '{testNameSpace}.DeltaTest+AnotherDerived'.");
        }

        [Fact]
        public void Put_UnRelatedType_Throws_Argument()
        {
            // Arrange
            Delta<Base> delta = new Delta<Base>(typeof(Derived));
            AnotherDerived unrelatedEntity = new AnotherDerived();

            // Act & Assert
            ExceptionAssert.ThrowsArgument(
                () => delta.Put(unrelatedEntity),
                "original",
                $"Cannot use Delta of type '{testNameSpace}.DeltaTest+Derived' on an entity of type '{testNameSpace}.DeltaTest+AnotherDerived'.");
        }

        [Fact]
        public void CopyChangedValues_UnRelatedType_Throws_Argument()
        {
            // Arrange
            Delta<Base> delta = new Delta<Base>(typeof(Derived));
            AnotherDerived unrelatedEntity = new AnotherDerived();

            // Act & Assert
            ExceptionAssert.ThrowsArgument(
                () => delta.CopyChangedValues(unrelatedEntity),
                "original",
                $"Cannot use Delta of type '{testNameSpace}.DeltaTest+Derived' on an entity of type '{testNameSpace}.DeltaTest+AnotherDerived'.");
        }

        [Fact]
        public void CopyUnchangedValues_UnRelatedType_Throws_Argument()
        {
            // Arrange
            Delta<Base> delta = new Delta<Base>(typeof(Derived));
            AnotherDerived unrelatedEntity = new AnotherDerived();

            // Act & Assert
            ExceptionAssert.ThrowsArgument(
                () => delta.CopyUnchangedValues(unrelatedEntity),
                "original",
                $"Cannot use Delta of type '{testNameSpace}.DeltaTest+Derived' on an entity of type '{testNameSpace}.DeltaTest+AnotherDerived'.");
        }

        public static TheoryDataSet<string, string, object> ODataFormatter_Can_Read_Delta_DataSet
            => new TheoryDataSet<string, string, object>()
                {
                    { "IntProperty", "23", 23 },
                    { "LongProperty", String.Format(CultureInfo.InvariantCulture, "'{0}'", Int64.MaxValue), Int64.MaxValue }, // longs are serialized as strings in odata json
                    { "LongProperty", String.Format(CultureInfo.InvariantCulture, "'{0}'", Int64.MinValue), Int64.MinValue }, // longs are serialized as strings in odata json
                    { "NullableIntProperty", "null", null },
                    { "BoolProperty", "true", true },
                    { "NullableBoolProperty", "null", null },
                    // TODO: Investigate how to add support for DataTime in webapi.odata, ODataLib v4 does not support it.
                    // { "DateTimeProperty", "'1992-01-01'", new DateTime(1992, 1, 1) },
                    { "DateTimeOffsetProperty", "'1992-01-01'", new DateTimeOffset(new DateTime(1992, 1, 1)) },
                    { "NullableDateTimeOffsetProperty", "'1992-01-01'", new DateTimeOffset(new DateTime(1992, 1, 1)) },
                    { "NullableDateTimeOffsetProperty", "null", null },
                    { "DateProperty", "'1997-07-01'", new Date(1997, 7, 1) },
                    { "NullableDateProperty", "null", null },
                    { "TimeOfDayProperty", "'10:11:12.0130000'", new TimeOfDay(10, 11, 12, 13) },
                    { "NullableTimeOfDayProperty", "null", null },
                    { "StringProperty", "'42'", "42" },
                    { "ComplexModelProperty", "{ 'ComplexIntProperty' : 42 }", new ComplexModel { ComplexIntProperty = 42 } },
                    { "CollectionProperty", "[ 1, 2, 3 ]", new Collection<int> { 1, 2, 3} },
                    { "ComplexModelCollectionProperty", "[ { 'ComplexIntProperty' : 42 } ]", new Collection<ComplexModel> { new ComplexModel { ComplexIntProperty = 42 } } }
                };

#if !NETCORE // TODO #939: Enable this test on AspNetCore.
        [Theory]
        [MemberData(nameof(ODataFormatter_Can_Read_Delta_DataSet))]
        public async Task ODataFormatter_Can_Read_Delta(string propertyName, string propertyJsonValue, object expectedValue)
        {
            // Arrange
            ODataConventionModelBuilder builder = ODataModelBuilderMocks.GetModelBuilderMock<ODataConventionModelBuilder>();
            builder.EntityType<DeltaModel>();
            builder.EntitySet<DeltaModel>("ignored");
            IEdmModel model = builder.GetEdmModel();
            IEnumerable<ODataMediaTypeFormatter> odataFormatters = ODataMediaTypeFormatters.Create();
            Delta<DeltaModel> delta;

            using (HttpRequestMessage request = new HttpRequestMessage { RequestUri = new Uri("http://localhost") })
            {
                IEdmEntitySet entitySet = model.EntityContainer.EntitySets().Single();
                HttpConfiguration config = new HttpConfiguration();
                config.MapODataServiceRoute("default", "", model);
                request.SetConfiguration(config);
                request.EnableODataDependencyInjectionSupport("default");
                request.ODataProperties().Path = new ODataPath(new EntitySetSegment(entitySet));
                IEnumerable<MediaTypeFormatter> perRequestFormatters = odataFormatters.Select(
                    (f) => f.GetPerRequestFormatterInstance(typeof(Delta<DeltaModel>), request, null));

                HttpContent content = new StringContent(String.Format("{{ '{0}' : {1} }}", propertyName, propertyJsonValue));
                content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json;IEEE754Compatible=true");

                // Act
                delta = await content.ReadAsAsync<Delta<DeltaModel>>(perRequestFormatters);
            }

            // Assert
            Assert.Equal(new[] { propertyName }, delta.GetChangedPropertyNames());
            Assert.True(delta.TryGetPropertyValue(propertyName, out object value));
            if (value is IDelta)
            {
                dynamic deltaNested = value as IDelta;
                value = deltaNested.GetInstance();
            }
            Assert.Equal(expectedValue, value);
        }
#endif

        public static TheoryDataSet<string, string, string, object> ODataFormatter_Can_Read_Delta_DataSet_WithAlias
            => new TheoryDataSet<string, string, string, object>()
                {
                    { "StringProperty", "StringPropertyAlias", "'42'", "42" },
                    { "ComplexModelProperty", "ComplexModelPropertyAlias", "{ 'ComplexIntPropertyAlias' : 42 }", new ComplexModelWithAlias { ComplexIntProperty = 42 } },
                    { "CollectionProperty", "CollectionPropertyAlias", "[ 1, 2, 3 ]", new Collection<int> { 1, 2, 3} },
                    { "ComplexModelCollectionProperty", "ComplexModelCollectionPropertyAlias", "[ { 'ComplexIntPropertyAlias' : 42 } ]", new Collection<ComplexModelWithAlias> { new ComplexModelWithAlias { ComplexIntProperty = 42 } } }
                };

#if !NETCORE // TODO #939: Enable this test on AspNetCore.
        [Theory]
        [MemberData(nameof(ODataFormatter_Can_Read_Delta_DataSet_WithAlias))]
        public async Task ODataFormatter_CanReadDelta_WithAlias(string propertyName, string propertyNameAlias, string propertyJsonValue, object expectedValue)
        {
            // Arrange
            ODataConventionModelBuilder builder = ODataModelBuilderMocks.GetModelBuilderMock<ODataConventionModelBuilder>();
            builder.ModelAliasingEnabled = true;
            builder.EntityType<DeltaModelWithAlias>();
            builder.EntitySet<DeltaModelWithAlias>("ignored");
            IEdmModel model = builder.GetEdmModel();
            IEnumerable<ODataMediaTypeFormatter> odataFormatters = ODataMediaTypeFormatters.Create();
            Delta<DeltaModelWithAlias> delta;

            using (HttpRequestMessage request = new HttpRequestMessage { RequestUri = new Uri("http://localhost") })
            {
                IEdmEntitySet entitySet = model.EntityContainer.EntitySets().Single();
                HttpConfiguration config = new HttpConfiguration();
                config.MapODataServiceRoute("default", "", model);
                request.SetConfiguration(config);
                request.EnableODataDependencyInjectionSupport("default");
                request.ODataProperties().Path = new ODataPath(new EntitySetSegment(entitySet));
                IEnumerable<MediaTypeFormatter> perRequestFormatters = odataFormatters.Select(
                    (f) => f.GetPerRequestFormatterInstance(typeof(Delta<DeltaModelWithAlias>), request, null));

                HttpContent content = new StringContent(String.Format("{{ '{0}' : {1} }}", propertyNameAlias, propertyJsonValue));
                content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

                // Act
                delta = await content.ReadAsAsync<Delta<DeltaModelWithAlias>>(perRequestFormatters);
            }

            // Assert
            Assert.Equal(new[] { propertyName }, delta.GetChangedPropertyNames());
            Assert.True(delta.TryGetPropertyValue(propertyName, out object value));
            if (value is IDelta)
            {
                dynamic deltaNested = value as IDelta;
                value = deltaNested.GetInstance();
            }
            Assert.Equal(expectedValue, value);
        }
#endif

        public static TheoryDataSet<Type> TypedDelta_Returns_Correct_ExpectedClrType_And_ActualType_DataSet
            => new TheoryDataSet<Type>()
                {
                    { typeof(SimpleOpenCustomer) },
                    { typeof(SimpleVipCustomer) }
                };

        [Theory]
        [MemberData(nameof(TypedDelta_Returns_Correct_ExpectedClrType_And_ActualType_DataSet))]
        public void TypedDelta_Returns_Correct_ExpectedClrType_And_ActualType(Type actualType)
        {
            // Arrange
            TypedDelta delta = new Delta<SimpleOpenCustomer>(actualType);

            // Act
            Type actualActualType = delta.StructuredType;
            Type actualExpectedType = delta.ExpectedClrType;

            // Assert
            Assert.Equal(typeof(SimpleOpenCustomer), actualExpectedType);
            Assert.Equal(actualType, actualActualType);
        }

        public static T GetDefaultValue<T>()
        {
            return default;
        }

        private class DeltaModel
        {
            public int IntProperty { get; set; }

            public int? NullableIntProperty { get; set; }

            public long LongProperty { get; set; }

            public long? NullableLongProperty { get; set; }

            public bool BoolProperty { get; set; }

            public bool? NullableBoolProperty { get; set; }

            public Guid GuidProperty { get; set; }

            public Guid? NullableGuidProperty { get; set; }

            public DateTimeOffset DateTimeOffsetProperty { get; set; }

            public DateTimeOffset? NullableDateTimeOffsetProperty { get; set; }

            public Date DateProperty { get; set; }

            public Date? NullableDateProperty { get; set; }

            public TimeOfDay TimeOfDayProperty { get; set; }

            public TimeOfDay? NullableTimeOfDayProperty { get; set; }

            public string StringProperty { get; set; }

            public ComplexModel ComplexModelProperty { get; set; }

            public Collection<int> CollectionProperty { get; set; }

            public Collection<ComplexModel> ComplexModelCollectionProperty { get; set; }
        }

        private class DeltaModelWithCollection
        {
            public DeltaModelWithCollection()
            {
                CollectionPropertyWithoutSet = new Collection<int>();
                ComplexModelCollectionPropertyWithOutSet = new Collection<ComplexModel>();
            }

            public Collection<int> CollectionPropertyWithoutSet { get; private set; }

            public Collection<ComplexModel> ComplexModelCollectionPropertyWithOutSet { get; private set; }
        }

        private class InvalidDeltaModel
        {
            public InvalidDeltaModel()
            {
                CollectionPropertyWithoutSetAndClear = new int[0];
            }

            public IEnumerable<int> CollectionPropertyWithoutSetAndNullValue { get; private set; }

            public IEnumerable<int> CollectionPropertyWithoutSetAndClear { get; private set; }
        }

        private class ComplexModel
        {
            public int ComplexIntProperty { get; set; }

            public int? ComplexNullableIntProperty { get; set; }

            public override bool Equals(object obj)
            {
                ComplexModel model = obj as ComplexModel;

                if (model == null)
                {
                    return false;
                }

                return ComplexIntProperty == model.ComplexIntProperty && ComplexNullableIntProperty == model.ComplexNullableIntProperty;
            }

            public override int GetHashCode()
            {
                throw new NotImplementedException();
            }
        }

        private abstract class AbstractBase
        {
        }

        private class Base
        {
            public int BaseInt { get; set; }

            public string BaseString { get; set; }
        }

        private class Derived : Base
        {
            public int DerivedInt { get; set; }

            public string DerivedString { get; set; }
        }

        private class DerivedDerived : Derived
        {
            public int DerivedDerivedInt { get; set; }

            public string DerivedDerivedString { get; set; }
        }

        private class AnotherDerived : Base
        {
        }

        [DataContract(Namespace = "com.contoso", Name = "DeltaModelAlias")]
        private class DeltaModelWithAlias
        {
            [DataMember(Name = "StringPropertyAlias")]
            public string StringProperty { get; set; }

            [DataMember(Name = "ComplexModelPropertyAlias")]
            public ComplexModelWithAlias ComplexModelProperty { get; set; }

            [DataMember(Name = "CollectionPropertyAlias")]
            public Collection<int> CollectionProperty { get; set; }

            [DataMember(Name = "ComplexModelCollectionPropertyAlias")]
            public Collection<ComplexModelWithAlias> ComplexModelCollectionProperty { get; set; }
        }

        [DataContract(Namespace = "com.contoso", Name = "ComplexModelAlias")]
        private class ComplexModelWithAlias
        {
            [DataMember(Name = "ComplexIntPropertyAlias")]
            public int ComplexIntProperty { get; set; }

            [DataMember(Name = "ComplexNullableIntPropertyAlias")]
            public int? ComplexNullableIntProperty { get; set; }

            public override bool Equals(object obj)
            {
                ComplexModelWithAlias model = obj as ComplexModelWithAlias;

                if (model == null)
                {
                    return false;
                }

                return ComplexIntProperty == model.ComplexIntProperty && ComplexNullableIntProperty == model.ComplexNullableIntProperty;
            }

            public override int GetHashCode()
            {
                throw new NotImplementedException();
            }
        }

        public class AnnotatedParent
        {
            public AnnotatedAddress Address { get; set; }
        }

        public class AnnotatedAddress
        {
            public string City { get; set; }
            public string State { get; set; }
            public IODataInstanceAnnotationContainer InstanceAnnotations { get; set; }
        }

        public class CustomerEntity
        {
            public int ID { get; set; }

            public string FirstName { get; set; }

            public string LastName { get; set; }

            public AddressEntity Address { get; set; }
        }

        public class AddressEntity : IEquatable<AddressEntity>
        {
            public int ID { get; set; }

            public string StreetAddress { get; set; }

            public string City { get; set; }

            public string State { get; set; }

            public int ZipCode { get; set; }

            public override bool Equals(object obj)
            {
                return Equals(obj as AddressEntity);
            }

            public bool Equals(AddressEntity other)
            {
                if (other is null)
                {
                    return false;
                }

                if (Object.ReferenceEquals(other, this))
                {
                    return true;
                }

                return ID == other.ID &&
                       StreetAddress == other.StreetAddress &&
                       City == other.City &&
                       State == other.State &&
                       ZipCode == other.ZipCode;
            }

            public override int GetHashCode()
            {
#if NETCOREAPP3_1_OR_GREATER
                return HashCode.Combine(ID, StreetAddress, City, State, ZipCode);
#else
                int hash = ID.GetHashCode();
                hash ^= StreetAddress?.GetHashCode() ?? 0;
                hash ^= City?.GetHashCode() ?? 0;
                hash ^= State?.GetHashCode() ?? 0;
                hash ^= ZipCode.GetHashCode();

                return hash;
#endif
            }
        }

        public class DerivedAddressEntity : AddressEntity
        {
            public string Region { get; set; }
        }

        public class DeepCompanyEntity
        {
            public int ID { get; set; }
            public DeepDepartmentEntity Department { get; set; }
        }

        public class DeepDepartmentEntity
        {
            public int ID { get; set; }
            public DeepLocationEntity Location { get; set; }
        }

        public class DeepLocationEntity
        {
            public int ID { get; set; }
            public string City { get; set; }
            public string Building { get; set; }
        }

        public class DynamicCompanyEntity
        {
            public int ID { get; set; }
            public AddressWithDynamicContainer Address { get; set; }
        }

        public class DynamicOpenEntity
        {
            public int ID { get; set; }
            public DynamicBranch DeclaredBranch { get; set; }
            public IDictionary<string, object> DynamicProperties { get; set; }
        }

        public class DynamicBranch
        {
            public DynamicValue DeclaredLeaf { get; set; }
            public IDictionary<string, object> DynamicProperties { get; set; }
        }

        public class DynamicValue
        {
            public string Allowed { get; set; }
            public string Blocked { get; set; }
            public string Other { get; set; }
        }

        public class ClassificationNode
        {
            public string Value { get; set; }
            public ClassificationNode Next { get; set; }
            public ClassificationNode Safe { get; set; }
            public DynamicValue Leaf { get; set; }
        }

        public class EqualDelta<T> : Delta<T> where T : class
        {
            public EqualDelta(Type structuralType, IEnumerable<string> updatableProperties, PropertyInfo dynamicDictionaryPropertyInfo)
                : base(structuralType, updatableProperties, dynamicDictionaryPropertyInfo)
            {
            }

            public override bool Equals(object obj)
            {
                return obj is TypedDelta;
            }

            public override int GetHashCode()
            {
                return 1;
            }
        }

        public class CustomCopyDelta : Delta<DynamicValue>
        {
            public new DynamicValue CopyChangedValues(DynamicValue original)
            {
                original.Allowed = "Custom";
                return original;
            }
        }

        public class CompatibleDelta : IDelta
        {
            private DynamicValue _instance = new DynamicValue();
            private HashSet<string> _changedProperties = new HashSet<string>();

            public DynamicValue GetInstance()
            {
                return _instance;
            }

            public DynamicValue CopyChangedValues(DynamicValue original)
            {
                foreach (string propertyName in _changedProperties)
                {
                    typeof(DynamicValue).GetProperty(propertyName).SetValue(original, typeof(DynamicValue).GetProperty(propertyName).GetValue(_instance));
                }

                return original;
            }

            public IEnumerable<string> GetChangedPropertyNames()
            {
                return _changedProperties;
            }

            public IEnumerable<string> GetUnchangedPropertyNames()
            {
                return typeof(DynamicValue).GetProperties().Select(property => property.Name).Except(_changedProperties);
            }

            public bool TrySetPropertyValue(string name, object value)
            {
                PropertyInfo property = typeof(DynamicValue).GetProperty(name);
                if (property == null)
                {
                    return false;
                }

                property.SetValue(_instance, value);
                _changedProperties.Add(name);
                return true;
            }

            public bool TryGetPropertyValue(string name, out object value)
            {
                PropertyInfo property = typeof(DynamicValue).GetProperty(name);
                value = property == null ? null : property.GetValue(_instance);
                return property != null;
            }

            public bool TryGetPropertyType(string name, out Type type)
            {
                PropertyInfo property = typeof(DynamicValue).GetProperty(name);
                type = property == null ? null : property.PropertyType;
                return property != null;
            }

            public void Clear()
            {
                _instance = new DynamicValue();
                _changedProperties = new HashSet<string>();
            }
        }

        public class CompatibleTypedDelta : TypedDelta
        {
            private DynamicValue _instance = new DynamicValue();
            private HashSet<string> _changedProperties = new HashSet<string>();

            public override Type StructuredType => typeof(DynamicValue);

            public override Type ExpectedClrType => typeof(DynamicValue);

            public DynamicValue GetInstance()
            {
                return _instance;
            }

            public DynamicValue CopyChangedValues(DynamicValue original)
            {
                foreach (string propertyName in _changedProperties)
                {
                    typeof(DynamicValue).GetProperty(propertyName).SetValue(original, typeof(DynamicValue).GetProperty(propertyName).GetValue(_instance));
                }

                return original;
            }

            public override IEnumerable<string> GetChangedPropertyNames()
            {
                return _changedProperties;
            }

            public override IEnumerable<string> GetUnchangedPropertyNames()
            {
                return typeof(DynamicValue).GetProperties().Select(property => property.Name).Except(_changedProperties);
            }

            public override bool TrySetPropertyValue(string name, object value)
            {
                PropertyInfo property = typeof(DynamicValue).GetProperty(name);
                if (property == null)
                {
                    return false;
                }

                property.SetValue(_instance, value);
                _changedProperties.Add(name);
                return true;
            }

            public override bool TryGetPropertyValue(string name, out object value)
            {
                PropertyInfo property = typeof(DynamicValue).GetProperty(name);
                value = property == null ? null : property.GetValue(_instance);
                return property != null;
            }

            public override bool TryGetPropertyType(string name, out Type type)
            {
                PropertyInfo property = typeof(DynamicValue).GetProperty(name);
                type = property == null ? null : property.PropertyType;
                return property != null;
            }

            public override void Clear()
            {
                _instance = new DynamicValue();
                _changedProperties = new HashSet<string>();
            }
        }

        public class AddressWithDynamicContainer
        {
            public int ID { get; set; }

            public string City { get; set; }

            public IDictionary<string, object> Dynamics { get; set; }

            public IDictionary<string, object> NonSetDynamics { get; }
        }
    }
}
