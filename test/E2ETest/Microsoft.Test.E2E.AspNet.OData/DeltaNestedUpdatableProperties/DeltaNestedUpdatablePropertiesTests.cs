//-----------------------------------------------------------------------------
// <copyright file="DeltaNestedUpdatablePropertiesTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNet.OData;
using Microsoft.AspNet.OData.Builder;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.AspNet.OData.Routing;
using Microsoft.AspNet.OData.Routing.Conventions;
using Microsoft.OData.Edm;
using Microsoft.Test.E2E.AspNet.OData.Common.Controllers;
using Microsoft.Test.E2E.AspNet.OData.Common.Execution;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties
{
    public class DeltaNestedCustomer
    {
        public int Id { get; set; }
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public DeltaNestedAddress Address { get; set; }
    }

    public class DeltaNestedAddress
    {
        public IODataInstanceAnnotationContainer InstanceAnnotations { get; set; }
        public string City { get; set; }
        public string State { get; set; }
        public string StreetAddress { get; set; }
        public int ZipCode { get; set; }
    }

    public class DeltaNestedDerivedAddress : DeltaNestedAddress
    {
    }

    public class DeltaNestedOpenCustomer
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool SafeProfileReused { get; set; }
        public DeltaNestedDynamicBranch Branch { get; set; }
        public IDictionary<string, object> DynamicProperties { get; set; }
    }

    public class DeltaNestedDynamicBranch
    {
        public DeltaNestedDynamicValue Profile { get; set; }
        public IDictionary<string, object> DynamicProperties { get; set; }
    }

    public class DeltaNestedDynamicValue
    {
        public string City { get; set; }
        public string State { get; set; }
        public int ZipCode { get; set; }
    }

    public class DeltaNestedCustomCopyDelta : Delta<DeltaNestedDynamicValue>
    {
        public new DeltaNestedDynamicValue CopyChangedValues(DeltaNestedDynamicValue original)
        {
            original.City = "Custom";
            return original;
        }
    }

    public class DeltaNestedCompatibleDelta : IDelta
    {
        private DeltaNestedDynamicValue _instance = new DeltaNestedDynamicValue();
        private HashSet<string> _changedProperties = new HashSet<string>();

        public DeltaNestedDynamicValue GetInstance()
        {
            return _instance;
        }

        public DeltaNestedDynamicValue CopyChangedValues(DeltaNestedDynamicValue original)
        {
            foreach (string propertyName in _changedProperties)
            {
                typeof(DeltaNestedDynamicValue).GetProperty(propertyName).SetValue(original,
                    typeof(DeltaNestedDynamicValue).GetProperty(propertyName).GetValue(_instance));
            }

            return original;
        }

        public IEnumerable<string> GetChangedPropertyNames()
        {
            return _changedProperties;
        }

        public IEnumerable<string> GetUnchangedPropertyNames()
        {
            return typeof(DeltaNestedDynamicValue).GetProperties().Select(property => property.Name).Except(_changedProperties);
        }

        public bool TrySetPropertyValue(string name, object value)
        {
            PropertyInfo property = typeof(DeltaNestedDynamicValue).GetProperty(name);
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
            PropertyInfo property = typeof(DeltaNestedDynamicValue).GetProperty(name);
            value = property == null ? null : property.GetValue(_instance);
            return property != null;
        }

        public bool TryGetPropertyType(string name, out Type type)
        {
            PropertyInfo property = typeof(DeltaNestedDynamicValue).GetProperty(name);
            type = property == null ? null : property.PropertyType;
            return property != null;
        }

        public void Clear()
        {
            _instance = new DeltaNestedDynamicValue();
            _changedProperties = new HashSet<string>();
        }
    }

    public class DeltaNestedCompatibleTypedDelta : TypedDelta
    {
        private DeltaNestedDynamicValue _instance = new DeltaNestedDynamicValue();
        private HashSet<string> _changedProperties = new HashSet<string>();

        public override Type StructuredType => typeof(DeltaNestedDynamicValue);

        public override Type ExpectedClrType => typeof(DeltaNestedDynamicValue);

        public DeltaNestedDynamicValue GetInstance()
        {
            return _instance;
        }

        public DeltaNestedDynamicValue CopyChangedValues(DeltaNestedDynamicValue original)
        {
            foreach (string propertyName in _changedProperties)
            {
                typeof(DeltaNestedDynamicValue).GetProperty(propertyName).SetValue(original,
                    typeof(DeltaNestedDynamicValue).GetProperty(propertyName).GetValue(_instance));
            }

            return original;
        }

        public override IEnumerable<string> GetChangedPropertyNames()
        {
            return _changedProperties;
        }

        public override IEnumerable<string> GetUnchangedPropertyNames()
        {
            return typeof(DeltaNestedDynamicValue).GetProperties().Select(property => property.Name).Except(_changedProperties);
        }

        public override bool TrySetPropertyValue(string name, object value)
        {
            PropertyInfo property = typeof(DeltaNestedDynamicValue).GetProperty(name);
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
            PropertyInfo property = typeof(DeltaNestedDynamicValue).GetProperty(name);
            value = property == null ? null : property.GetValue(_instance);
            return property != null;
        }

        public override bool TryGetPropertyType(string name, out Type type)
        {
            PropertyInfo property = typeof(DeltaNestedDynamicValue).GetProperty(name);
            type = property == null ? null : property.PropertyType;
            return property != null;
        }

        public override void Clear()
        {
            _instance = new DeltaNestedDynamicValue();
            _changedProperties = new HashSet<string>();
        }
    }

    public class DeltaNestedCustomersController : TestODataController
    {
        // The customer whose nested Address is treated as server-protected: the controller removes
        // "Address" from the delta's UpdatableProperties so a PATCH cannot change the nested resource.
        private const int ProtectedNestedCustomerKey = 1;

        public ITestActionResult Patch([FromODataUri] int key, Delta<DeltaNestedCustomer> delta)
        {
            var original = CreateCustomer(key);

            if (key >= 90 && key <= 93)
            {
                object nested;
                delta.TryGetNestedPropertyValue("Address", out nested);
                IDelta address = key == 93 ? (IDelta)new Delta<DeltaNestedAddress>(typeof(DeltaNestedDerivedAddress), null, null, isComplexType: true) : new Delta<DeltaNestedDerivedAddress>();
                address.TrySetPropertyValue("City", ((Delta<DeltaNestedAddress>)nested).GetInstance().City);
                delta.Clear();
                delta.TrySetPropertyValue("Address", address);
                original.Address = key == 92 ? null : key == 91 ? new DeltaNestedDerivedAddress { City = "Existing" } : new DeltaNestedAddress { City = "Existing" };
                try
                {
                    delta.Patch(original);
                }
                catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    return BadRequest("Address type does not match.");
                }

                return Ok(original);
            }

            if (key == ProtectedNestedCustomerKey)
            {
                delta.UpdatableProperties.Remove("Address");
            }

            if (key >= 10)
            {
                if (key != 16)
                {
                    original.Address = null;
                }

                object value;
                if (delta.TryGetNestedPropertyValue("Address", out value) && value is Delta<DeltaNestedAddress>)
                {
                    Delta<DeltaNestedAddress> address = (Delta<DeltaNestedAddress>)value;
                    if (key >= 120 && key <= 125)
                    {
                        if (key == 120 || key == 123 || key == 124)
                        {
                            address.TrySetPropertyValue("InstanceAnnotations", null);
                        }
                        if (key == 121)
                        {
                            address.TrySetPropertyValue("InstanceAnnotations", new ODataInstanceAnnotationContainer());
                        }
                        if (key == 124)
                        {
                            ODataInstanceAnnotationContainer annotations = new ODataInstanceAnnotationContainer();
                            annotations.AddResourceAnnotation("NS.Note", "Resource");
                            annotations.AddPropertyAnnotation("City", "NS.Note", "Property");
                            address.TrySetPropertyValue("InstanceAnnotations", annotations);
                        }
                        if (key != 125)
                        {
                            address.UpdatableProperties.Remove("State");
                        }
                    }
                    else if (key == 12)
                    {
                        address.UpdatableProperties.Clear();
                    }
                    else if (key != 10)
                    {
                        address.UpdatableProperties.Remove("City");
                        if (key == 13)
                        {
                            address.UpdatableProperties.Add("City");
                        }
                        else if (key == 14)
                        {
                            address.UpdatableProperties.Remove("State");
                        }
                    }
                }
            }

            delta.Patch(original);
            return Ok(original);
        }

        public ITestActionResult Put([FromODataUri] int key, Delta<DeltaNestedCustomer> delta)
        {
            DeltaNestedCustomer original = CreateCustomer(key);
            if (key >= 90 && key <= 93)
            {
                object nested;
                delta.TryGetNestedPropertyValue("Address", out nested);
                IDelta address = key == 93 ? (IDelta)new Delta<DeltaNestedAddress>(typeof(DeltaNestedDerivedAddress), null, null, isComplexType: true) : new Delta<DeltaNestedDerivedAddress>();
                address.TrySetPropertyValue("City", ((Delta<DeltaNestedAddress>)nested).GetInstance().City);
                delta.Clear();
                delta.TrySetPropertyValue("Address", address);
                original.Address = key == 92 ? null : key == 91 ? new DeltaNestedDerivedAddress { City = "Existing" } : new DeltaNestedAddress { City = "Existing" };
                try
                {
                    delta.Put(original);
                }
                catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    return BadRequest("Address type does not match.");
                }

                return Ok(original);
            }

            if (key != 16)
            {
                original.Address = null;
            }

            object value;
            if (delta.TryGetNestedPropertyValue("Address", out value) && value is Delta<DeltaNestedAddress>)
            {
                Delta<DeltaNestedAddress> address = (Delta<DeltaNestedAddress>)value;
                if (key >= 120 && key <= 125)
                {
                    if (key == 120 || key == 123 || key == 124)
                    {
                        address.TrySetPropertyValue("InstanceAnnotations", null);
                    }
                    if (key == 121)
                    {
                        address.TrySetPropertyValue("InstanceAnnotations", new ODataInstanceAnnotationContainer());
                    }
                    if (key == 124)
                    {
                        ODataInstanceAnnotationContainer annotations = new ODataInstanceAnnotationContainer();
                        annotations.AddResourceAnnotation("NS.Note", "Resource");
                        annotations.AddPropertyAnnotation("City", "NS.Note", "Property");
                        address.TrySetPropertyValue("InstanceAnnotations", annotations);
                    }
                    if (key != 125)
                    {
                        address.UpdatableProperties.Remove("State");
                    }
                }
                else if (key == 12)
                {
                    address.UpdatableProperties.Clear();
                }
                else if (key != 10)
                {
                    address.UpdatableProperties.Remove("City");
                    if (key == 13)
                    {
                        address.UpdatableProperties.Add("City");
                    }
                    else if (key == 14)
                    {
                        address.UpdatableProperties.Remove("State");
                    }
                }
            }

            delta.Put(original);
            return Ok(original);
        }

        private static DeltaNestedCustomer CreateCustomer(int key)
        {
            return new DeltaNestedCustomer
            {
                Id = key,
                FirstName = "Bob",
                LastName = "Smith",
                Address = new DeltaNestedAddress
                {
                    City = "Redmond",
                    State = "WA",
                    StreetAddress = "21110 NE 44th St",
                    ZipCode = 98074
                }
            };
        }
    }

    public class DeltaNestedOpenCustomersController : TestODataController
    {
        public ITestActionResult Patch([FromODataUri] int key, Delta<DeltaNestedOpenCustomer> delta)
        {
            DeltaNestedOpenCustomer original = CreateCustomer(key);
            DeltaNestedDynamicValue safeInstance;
            ConfigureDelta(key, delta, out safeInstance);

            delta.Patch(original);
            if (safeInstance != null)
            {
                bool reused = ReferenceEquals(safeInstance, original.Branch.DynamicProperties["SafeProfile"]);
                original.SafeProfileReused = reused;
            }

            return Ok(original);
        }

        public ITestActionResult Put([FromODataUri] int key, Delta<DeltaNestedOpenCustomer> delta)
        {
            DeltaNestedOpenCustomer original = CreateCustomer(key);
            DeltaNestedDynamicValue safeInstance;
            ConfigureDelta(key, delta, out safeInstance);

            delta.Put(original);
            if (safeInstance != null)
            {
                bool reused = ReferenceEquals(safeInstance, original.Branch.DynamicProperties["SafeProfile"]);
                original.SafeProfileReused = reused;
            }

            return Ok(original);
        }

        private static void ConfigureDelta(int key, Delta<DeltaNestedOpenCustomer> delta, out DeltaNestedDynamicValue safeInstance)
        {
            safeInstance = null;
            if (key >= 100 && key <= 103)
            {
                var custom = new DeltaNestedCustomCopyDelta();
                custom.TrySetPropertyValue("City", "Incoming");
                delta.TrySetPropertyValue("Profile", custom);
                if (key != 100)
                {
                    delta.Patch(delta.GetInstance());
                }
                if (key == 102)
                {
                    custom.Clear();
                }
                else if (key == 103)
                {
                    delta.TrySetPropertyValue("Profile", null);
                    delta.TrySetPropertyValue("Profile", custom);
                }
                custom.TrySetPropertyValue("City", "Later");
                return;
            }

            if (key >= 70 && key <= 85)
            {
                if (key >= 80)
                {
                    delta.Patch(delta.GetInstance());
                }

                IDictionary<string, object> backing = delta.GetInstance().DynamicProperties;
                int mode = key >= 80 ? key - 80 : key - 70;
                if (mode == 0)
                {
                    backing["Profile"] = "Replacement";
                }
                else if (mode == 1)
                {
                    backing["Profile"] = null;
                }
                else if (mode == 2)
                {
                    backing["Profile"] = new DeltaNestedDynamicValue { City = "Plain", State = "PlainState", ZipCode = 2 };
                }
                else if (mode == 3)
                {
                    var replacement = new Delta<DeltaNestedDynamicValue>();
                    replacement.TrySetPropertyValue("City", "BuiltIn");
                    replacement.TrySetPropertyValue("State", "Filtered");
                    replacement.TrySetPropertyValue("ZipCode", 3);
                    replacement.UpdatableProperties.Remove("State");
                    backing["Profile"] = replacement;
                }
                else if (mode == 4)
                {
                    var replacement = new DeltaNestedCompatibleDelta();
                    replacement.TrySetPropertyValue("City", "Custom");
                    replacement.TrySetPropertyValue("ZipCode", 4);
                    backing["Profile"] = replacement;
                }
                else
                {
                    backing.Remove("Profile");
                    backing["Profile"] = new DeltaNestedDynamicValue { City = "Readded", State = "ReaddedState", ZipCode = 5 };
                }
            }

            if (key == 30 || key == 31)
            {
                IDelta compatible = key == 30 ? (IDelta)new DeltaNestedCompatibleDelta() : new DeltaNestedCompatibleTypedDelta();
                compatible.TrySetPropertyValue("City", "Custom");
                compatible.TrySetPropertyValue("State", null);
                compatible.TrySetPropertyValue("ZipCode", 7);
                delta.TrySetPropertyValue("Profile", compatible);
            }

            if (key >= 40 && key <= 42)
            {
                object branchValue;
                delta.TryGetNestedPropertyValue("Branch", out branchValue);
                Delta<DeltaNestedDynamicBranch> branch = (Delta<DeltaNestedDynamicBranch>)branchValue;
                object profileValue;
                branch.TryGetNestedPropertyValue("Profile", out profileValue);
                Delta<DeltaNestedDynamicValue> profile = (Delta<DeltaNestedDynamicValue>)profileValue;
                if (key == 41 || key == 42)
                {
                    profile.UpdatableProperties.Remove("City");
                    if (key == 42)
                    {
                        profile.UpdatableProperties.Remove("State");
                    }
                }

                Delta<DeltaNestedDynamicValue> safeProfile = new Delta<DeltaNestedDynamicValue>();
                safeProfile.TrySetPropertyValue("City", "Safe");
                branch.TrySetPropertyValue("SafeProfile", safeProfile);
                safeInstance = safeProfile.GetInstance();
                if (key == 42)
                {
                    Delta<DeltaNestedDynamicValue> secondRestrictedProfile = new Delta<DeltaNestedDynamicValue>();
                    secondRestrictedProfile.TrySetPropertyValue("City", "Second");
                    secondRestrictedProfile.TrySetPropertyValue("State", "Blocked");
                    secondRestrictedProfile.UpdatableProperties.Remove("State");
                    branch.TrySetPropertyValue("SecondRestrictedProfile", secondRestrictedProfile);
                }
            }

            if (key >= 50 && key <= 59)
            {
                object firstValue;
                delta.TryGetPropertyValue("Profile", out firstValue);
                Delta<DeltaNestedDynamicValue> first = (Delta<DeltaNestedDynamicValue>)firstValue;
                Delta<DeltaNestedDynamicValue> second = null;
                if (key >= 55)
                {
                    object secondValue;
                    delta.TryGetPropertyValue("SecondProfile", out secondValue);
                    second = (Delta<DeltaNestedDynamicValue>)secondValue;
                }

                delta.Patch(delta.GetInstance());
                int mode = (key - 50) % 5;
                if (mode == 0)
                {
                    first.TrySetPropertyValue("City", "FirstCurrent");
                    second?.TrySetPropertyValue("City", "SecondCurrent");
                }
                else
                {
                    first.Clear();
                    second?.Clear();
                    if (mode != 1)
                    {
                        first.TrySetPropertyValue("City", mode == 4 ? "FirstObsolete" : "FirstCurrent");
                        second?.TrySetPropertyValue("City", mode == 4 ? "SecondObsolete" : "SecondCurrent");
                    }

                    if (mode == 3)
                    {
                        first.TrySetPropertyValue("State", "FirstState");
                        first.TrySetPropertyValue("ZipCode", 2);
                        second?.TrySetPropertyValue("State", "SecondState");
                        second?.TrySetPropertyValue("ZipCode", 2);
                    }
                    else if (mode == 4)
                    {
                        first.Clear();
                        first.TrySetPropertyValue("City", "FirstCurrent");
                        first.TrySetPropertyValue("State", "FirstState");
                        first.TrySetPropertyValue("ZipCode", 3);
                        if (second != null)
                        {
                            second.Clear();
                            second.TrySetPropertyValue("City", "SecondCurrent");
                            second.TrySetPropertyValue("State", "SecondState");
                            second.TrySetPropertyValue("ZipCode", 3);
                        }
                    }
                }
            }

            object value;
            if (delta.TryGetPropertyValue("Profile", out value) && value is Delta<DeltaNestedDynamicValue>)
            {
                Delta<DeltaNestedDynamicValue> profile = (Delta<DeltaNestedDynamicValue>)value;
                ConfigureProfile(key, profile);
            }
        }

        private static void ConfigureProfile(int key, Delta<DeltaNestedDynamicValue> profile)
        {
            if (key == 22)
            {
                profile.UpdatableProperties.Clear();
            }
            else if (key >= 21 && key <= 24)
            {
                profile.UpdatableProperties.Remove("City");
                if (key == 23)
                {
                    profile.UpdatableProperties.Add("City");
                }
                else if (key == 24)
                {
                    profile.UpdatableProperties.Remove("State");
                }
            }
            else if (key == 41 || key == 42)
            {
                profile.UpdatableProperties.Remove("City");
                if (key == 42)
                {
                    profile.UpdatableProperties.Remove("State");
                }
            }
        }

        private static DeltaNestedOpenCustomer CreateCustomer(int key)
        {
            return new DeltaNestedOpenCustomer
            {
                Id = key,
                Name = "Original",
                Branch = new DeltaNestedDynamicBranch
                {
                    DynamicProperties = new Dictionary<string, object>()
                },
                DynamicProperties = new Dictionary<string, object>
                {
                    { "Profile", new DeltaNestedDynamicValue { City = "Redmond", State = "OR", ZipCode = 1 } },
                    { "ExistingNeighbor", "Retained" }
                }
            };
        }
    }

    public class DeltaNestedUpdatablePropertiesTests : WebHostTestBase
    {
        public DeltaNestedUpdatablePropertiesTests(WebHostTestFixture fixture)
            : base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.MapODataServiceRoute(
                routeName: "odata",
                routePrefix: "odata",
                model: GetEdmModel(configuration),
                pathHandler: new DefaultODataPathHandler(),
                routingConventions: ODataRoutingConventions.CreateDefault());
        }

        protected static IEdmModel GetEdmModel(WebRouteConfiguration configuration)
        {
            var builder = configuration.CreateConventionModelBuilder();
            builder.ComplexType<DeltaNestedDynamicValue>();
            builder.ComplexType<DeltaNestedDynamicBranch>();
            builder.ComplexType<DeltaNestedDerivedAddress>();
            builder.EntitySet<DeltaNestedCustomer>("DeltaNestedCustomers");
            builder.EntitySet<DeltaNestedOpenCustomer>("DeltaNestedOpenCustomers");
            builder.Namespace = typeof(DeltaNestedOpenCustomer).Namespace;
            return builder.GetEdmModel();
        }

        [Theory]
        [InlineData("PATCH", 120)]
        [InlineData("PUT", 120)]
        [InlineData("PATCH", 121)]
        [InlineData("PUT", 121)]
        [InlineData("PATCH", 122)]
        [InlineData("PUT", 122)]
        [InlineData("PATCH", 123)]
        [InlineData("PUT", 123)]
        [InlineData("PATCH", 124)]
        [InlineData("PUT", 124)]
        [InlineData("PATCH", 125)]
        [InlineData("PUT", 125)]
        public async Task ApplyNestedChanges_PreservesAnnotationContainerOnFreshChildOverHttp(string method, int key)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedCustomers(" + key + ")");
            request.Headers.TryAddWithoutValidation("Prefer", "odata.include-annotations=\"*\"");
            request.Content = new StringContent("{\"Address\":{\"@NS.Note\":\"Resource\",\"City@NS.Note\":\"Property\",\"City\":\"Incoming\",\"State\":\"Incoming state\"}}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Incoming", (string)result["Address"]["City"]);
            Assert.Equal(key == 125 ? "Incoming state" : null, (string)result["Address"]["State"]);
            Assert.Equal(key == 122 || key == 124 || key == 125 ? "Resource" : null, (string)result["Address"]["@NS.Note"]);
            Assert.Equal(key == 122 || key == 124 || key == 125 ? "Property" : null, (string)result["Address"]["City@NS.Note"]);
        }

        [Theory]
        [InlineData("PATCH", 100)]
        [InlineData("PUT", 100)]
        [InlineData("PATCH", 101)]
        [InlineData("PUT", 101)]
        [InlineData("PATCH", 102)]
        [InlineData("PUT", 102)]
        [InlineData("PATCH", 103)]
        [InlineData("PUT", 103)]
        public async Task ApplyDynamicChanges_InvokesSubclassCopyAfterMaterializationOverHttp(string method, int key)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(" + key + ")");
            request.Content = new StringContent("{\"First\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"First\"},\"Profile\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"Incoming\"}}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Custom", (string)result["Profile"]["City"]);
            Assert.Equal("First", (string)result["First"]["City"]);
        }

        [Theory]
        [InlineData("PATCH", 90)]
        [InlineData("PUT", 90)]
        [InlineData("PATCH", 91)]
        [InlineData("PUT", 91)]
        [InlineData("PATCH", 92)]
        [InlineData("PUT", 92)]
        [InlineData("PATCH", 93)]
        [InlineData("PUT", 93)]
        public async Task ApplyNestedChanges_PreservesExistingTargetTypeBehaviorOverHttp(string method, int key)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedCustomers(" + key + ")");
            request.Content = new StringContent("{\"Address\":{\"City\":\"Updated\"}}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            if (key == 90)
            {
                Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Contains("Address type does not match.", content);
            }
            else
            {
                Assert.True(response.IsSuccessStatusCode, content);
                var result = JObject.Parse(content);
                Assert.Equal("Updated", (string)result["Address"]["City"]);
            }
        }

        [Fact]
        public async Task Patch_DoesNotApplyNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
        {
            // Arrange - customer 1's nested Address is removed from UpdatableProperties by the controller.
            var request = new HttpRequestMessage(new HttpMethod("PATCH"), this.BaseAddress + "/odata/DeltaNestedCustomers(1)");
            dynamic body = new ExpandoObject();
            body.FirstName = "Alice";
            body.Address = new { City = "Sammamish", StreetAddress = "23213 NE 15th Ct" };
            request.Content = new StringContent(JsonConvert.SerializeObject(body));
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            // Act
            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            // Assert
            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            // The structural property still flows through.
            Assert.Equal("Alice", (string)result["FirstName"]);
            // The nested resource is left exactly as it was; the delta's Address is not copied.
            Assert.Equal("Redmond", (string)result["Address"]["City"]);
            Assert.Equal("21110 NE 44th St", (string)result["Address"]["StreetAddress"]);
        }

        [Fact]
        public async Task Patch_AppliesNestedResource_WhenUpdatablePropertiesUntrimmed()
        {
            // Arrange - customer 2 is not protected; the default (untrimmed) behavior applies the nested Address.
            var request = new HttpRequestMessage(new HttpMethod("PATCH"), this.BaseAddress + "/odata/DeltaNestedCustomers(2)");
            dynamic body = new ExpandoObject();
            body.FirstName = "Alice";
            body.Address = new { City = "Sammamish" };
            request.Content = new StringContent(JsonConvert.SerializeObject(body));
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            // Act
            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            // Assert
            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Alice", (string)result["FirstName"]);
            // The changed nested value is copied and the unchanged nested values are retained.
            Assert.Equal("Sammamish", (string)result["Address"]["City"]);
            Assert.Equal("WA", (string)result["Address"]["State"]);
        }

        [Theory]
        [InlineData("PATCH", 10, "Sammamish", "WA", 98074)]
        [InlineData("PUT", 10, "Sammamish", "WA", 98074)]
        [InlineData("PATCH", 11, null, "WA", 98074)]
        [InlineData("PUT", 11, null, "WA", 98074)]
        [InlineData("PATCH", 12, null, null, 0)]
        [InlineData("PUT", 12, null, null, 0)]
        [InlineData("PATCH", 13, "Sammamish", "WA", 98074)]
        [InlineData("PUT", 13, "Sammamish", "WA", 98074)]
        [InlineData("PATCH", 14, null, null, 98074)]
        [InlineData("PUT", 14, null, null, 98074)]
        [InlineData("PATCH", 16, "Redmond", "WA", 98074)]
        [InlineData("PUT", 16, "Redmond", "WA", 98074)]
        public async Task ApplyNestedChanges_HonorsTheConfiguredChildProperties(string method, int mode, string city, string state, int zipCode)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedCustomers(" + mode + ")");
            request.Content = new StringContent("{\"FirstName\":\"Updated\",\"Address\":{\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074}}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["FirstName"]);
            Assert.Equal(city, (string)result["Address"]["City"]);
            Assert.Equal(state, (string)result["Address"]["State"]);
            Assert.Equal(zipCode, (int)result["Address"]["ZipCode"]);
        }

        [Theory]
        [InlineData("PATCH", "{\"FirstName\":\"Updated\",\"Address\":null}")]
        [InlineData("PUT", "{\"FirstName\":\"Updated\",\"Address\":null}")]
        [InlineData("PATCH", "{\"FirstName\":\"Updated\"}")]
        [InlineData("PUT", "{\"FirstName\":\"Updated\"}")]
        public async Task ApplyNestedChanges_PreservesANullOrOmittedChild(string method, string payload)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedCustomers(11)");
            request.Content = new StringContent(payload);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["FirstName"]);
            Assert.Equal(JTokenType.Null, result["Address"].Type);
        }

        [Theory]
        [InlineData("PATCH", 20, "Sammamish", "WA", 98074)]
        [InlineData("PUT", 20, "Sammamish", "WA", 98074)]
        [InlineData("PATCH", 21, null, "WA", 98074)]
        [InlineData("PUT", 21, null, "WA", 98074)]
        [InlineData("PATCH", 22, null, null, 0)]
        [InlineData("PUT", 22, null, null, 0)]
        [InlineData("PATCH", 23, "Sammamish", "WA", 98074)]
        [InlineData("PUT", 23, "Sammamish", "WA", 98074)]
        [InlineData("PATCH", 24, null, null, 98074)]
        [InlineData("PUT", 24, null, null, 98074)]
        public async Task ApplyDynamicChanges_HonorsTheConfiguredChildProperties(string method, int mode, string city, string state, int zipCode)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(" + mode + ")");
            request.Content = new StringContent("{\"Name\":\"Updated\",\"Profile\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"Allowed\"}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["Name"]);
            Assert.Equal(city, (string)result["Profile"]["City"]);
            Assert.Equal(state, (string)result["Profile"]["State"]);
            Assert.Equal(zipCode, (int)result["Profile"]["ZipCode"]);
            Assert.Equal("Allowed", (string)result["Neighbor"]);
        }

        [Theory]
        [InlineData("PATCH", 70, "scalar")]
        [InlineData("PUT", 70, "scalar")]
        [InlineData("PATCH", 80, "scalar")]
        [InlineData("PUT", 80, "scalar")]
        [InlineData("PATCH", 71, "null")]
        [InlineData("PUT", 71, "null")]
        [InlineData("PATCH", 81, "null")]
        [InlineData("PUT", 81, "null")]
        [InlineData("PATCH", 72, "object")]
        [InlineData("PUT", 72, "object")]
        [InlineData("PATCH", 82, "object")]
        [InlineData("PUT", 82, "object")]
        [InlineData("PATCH", 73, "delta")]
        [InlineData("PUT", 73, "delta")]
        [InlineData("PATCH", 83, "delta")]
        [InlineData("PUT", 83, "delta")]
        [InlineData("PATCH", 74, "custom")]
        [InlineData("PUT", 74, "custom")]
        [InlineData("PATCH", 84, "custom")]
        [InlineData("PUT", 84, "custom")]
        [InlineData("PATCH", 75, "readd")]
        [InlineData("PUT", 75, "readd")]
        [InlineData("PATCH", 85, "readd")]
        [InlineData("PUT", 85, "readd")]
        public async Task ApplyDynamicChanges_HonorsBackingDictionaryReplacementsOverHttp(string method, int key, string replacement)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(" + key + ")");
            request.Content = new StringContent("{\"Name\":\"Updated\",\"Profile\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"Obsolete\",\"State\":\"Obsolete\",\"ZipCode\":1},\"Sibling\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"Sibling\",\"ZipCode\":9},\"Neighbor\":\"Allowed\"}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["Name"]);
            Assert.Equal("Allowed", (string)result["Neighbor"]);
            Assert.Equal("Sibling", (string)result["Sibling"]["City"]);
            Assert.Equal(9, (int)result["Sibling"]["ZipCode"]);
            Assert.Equal(method == "PATCH" ? "Retained" : null, (string)result["ExistingNeighbor"]);
            if (replacement == "scalar")
            {
                Assert.Equal(JTokenType.String, result["Profile"].Type);
                Assert.Equal("Replacement", (string)result["Profile"]);
            }
            else if (replacement == "null")
            {
                Assert.Null(result["Profile"]);
            }
            else
            {
                Assert.Equal(replacement == "delta" ? "BuiltIn" : replacement == "custom" ? "Custom" : replacement == "readd" ? "Readded" : "Plain", (string)result["Profile"]["City"]);
                Assert.Equal(replacement == "object" ? "PlainState" : replacement == "readd" ? "ReaddedState" : null, (string)result["Profile"]["State"]);
                Assert.Equal(replacement == "delta" ? 3 : replacement == "custom" ? 4 : replacement == "readd" ? 5 : 2, (int)result["Profile"]["ZipCode"]);
            }
        }

        [Theory]
        [InlineData("PATCH", 0, false)]
        [InlineData("PUT", 0, false)]
        [InlineData("PATCH", 0, true)]
        [InlineData("PUT", 0, true)]
        [InlineData("PATCH", 1, false)]
        [InlineData("PUT", 1, false)]
        [InlineData("PATCH", 1, true)]
        [InlineData("PUT", 1, true)]
        [InlineData("PATCH", 2, false)]
        [InlineData("PUT", 2, false)]
        [InlineData("PATCH", 2, true)]
        [InlineData("PUT", 2, true)]
        [InlineData("PATCH", 3, false)]
        [InlineData("PUT", 3, false)]
        [InlineData("PATCH", 3, true)]
        [InlineData("PUT", 3, true)]
        [InlineData("PATCH", 4, false)]
        [InlineData("PUT", 4, false)]
        [InlineData("PATCH", 4, true)]
        [InlineData("PUT", 4, true)]
        public async Task ApplyDynamicChanges_UsesCurrentChildAfterClearOverHttp(string method, int mode, bool twoChildren)
        {
            int key = 50 + mode + (twoChildren ? 5 : 0);
            string secondProperty = twoChildren
                ? ",\"SecondProfile\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"SecondInitial\",\"State\":\"SecondInitial\",\"ZipCode\":1}"
                : string.Empty;
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(" + key + ")");
            request.Content = new StringContent("{\"Name\":\"Updated\",\"Profile\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"FirstInitial\",\"State\":\"FirstInitial\",\"ZipCode\":1}" + secondProperty + ",\"Neighbor\":\"Allowed\"}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["Name"]);
            Assert.Equal(mode == 1 ? null : "FirstCurrent", (string)result["Profile"]["City"]);
            Assert.Equal(mode == 0 ? "FirstInitial" : mode >= 3 ? "FirstState" : null, (string)result["Profile"]["State"]);
            Assert.Equal(mode == 0 ? 1 : mode == 3 ? 2 : mode == 4 ? 3 : 0, (int)result["Profile"]["ZipCode"]);
            Assert.Equal("Allowed", (string)result["Neighbor"]);
            Assert.Equal(method == "PATCH" ? "Retained" : null, (string)result["ExistingNeighbor"]);
            if (twoChildren)
            {
                Assert.Equal(mode == 1 ? null : "SecondCurrent", (string)result["SecondProfile"]["City"]);
                Assert.Equal(mode == 0 ? "SecondInitial" : mode >= 3 ? "SecondState" : null, (string)result["SecondProfile"]["State"]);
                Assert.Equal(mode == 0 ? 1 : mode == 3 ? 2 : mode == 4 ? 3 : 0, (int)result["SecondProfile"]["ZipCode"]);
            }
            else
            {
                Assert.Null(result["SecondProfile"]);
            }
        }

        [Theory]
        [InlineData("PATCH")]
        [InlineData("PUT")]
        public async Task ApplyDynamicChanges_RemovesANullValue(string method)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(25)");
            request.Content = new StringContent("{\"Name\":\"Updated\",\"Profile\":null,\"Neighbor\":\"Allowed\"}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["Name"]);
            Assert.Null(result["Profile"]);
            Assert.Equal("Allowed", (string)result["Neighbor"]);
        }

        [Theory]
        [InlineData("PATCH", 30, "Custom", null, 7)]
        [InlineData("PUT", 30, "Custom", null, 7)]
        [InlineData("PATCH", 31, "Custom", null, 7)]
        [InlineData("PUT", 31, "Custom", null, 7)]
        [InlineData("PATCH", 32, "BuiltIn", "WA", 8)]
        [InlineData("PUT", 32, "BuiltIn", "WA", 8)]
        public async Task ApplyDynamicChanges_AcceptsCompatibleCustomDeltaOverHttp(string method, int mode, string city, string state, int zipCode)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(" + mode + ")");
            request.Content = new StringContent(mode == 32
                ? "{\"Name\":\"Updated\",\"Profile\":{\"@odata.type\":\"#Microsoft.Test.E2E.AspNet.OData.DeltaNestedUpdatableProperties.DeltaNestedDynamicValue\",\"City\":\"BuiltIn\",\"State\":\"WA\",\"ZipCode\":8}}"
                : "{\"Name\":\"Updated\"}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.Equal("Updated", (string)result["Name"]);
            Assert.Equal(city, (string)result["Profile"]["City"]);
            Assert.Equal(state, (string)result["Profile"]["State"]);
            Assert.Equal(zipCode, (int)result["Profile"]["ZipCode"]);
        }

        [Theory]
        [InlineData("PATCH", 40, "Sammamish", "WA")]
        [InlineData("PUT", 40, "Sammamish", "WA")]
        [InlineData("PATCH", 41, null, "WA")]
        [InlineData("PUT", 41, null, "WA")]
        [InlineData("PATCH", 42, null, null)]
        [InlineData("PUT", 42, null, null)]
        public async Task ApplyNestedChanges_PreservesUnfilteredSiblingInstancesOverHttp(string method, int mode, string city, string state)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), this.BaseAddress + "/odata/DeltaNestedOpenCustomers(" + mode + ")");
            request.Content = new StringContent("{\"Name\":\"Updated\",\"Branch\":{\"Profile\":{\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074}}}");
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");

            var response = await this.Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Assert.True(response.IsSuccessStatusCode, content);
            var result = JObject.Parse(content);
            Assert.True((bool)result["SafeProfileReused"]);
            Assert.Equal(city, (string)result["Branch"]["Profile"]["City"]);
            Assert.Equal(state, (string)result["Branch"]["Profile"]["State"]);
            Assert.Equal("Safe", (string)result["Branch"]["SafeProfile"]["City"]);
            if (mode == 42)
            {
                Assert.Null((string)result["Branch"]["SecondRestrictedProfile"]["State"]);
            }
        }
    }
}
