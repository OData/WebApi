//-----------------------------------------------------------------------------
// <copyright file="ParameterAliasPortTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.AspNet.OData.Test.Abstraction;
using Microsoft.AspNet.OData.Test.Batch;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Microsoft.AspNet.OData.Test.Query
{
    public class ParameterAliasPortTests
    {
        [Theory]
        [InlineData("$orderby=Id")]
        [InlineData("$orderby=@p0&@p0=Id")]
        [InlineData("$orderby=@p0,@p1&@p0=Name&@p1=Id")]
        [InlineData("$filter=Id eq @p0&@p0=2")]
        [InlineData("$filter=Name eq @p0&@p0=null")]
        public async Task ControllerAcceptsSimpleAndNullParameterAliases(string query)
        {
            using (TestServer server = TestServerFactory.Create(new[] { typeof(BatchTestCustomersController) }, routes =>
            {
                var builder = ODataConventionModelBuilderFactory.Create(routes);
                builder.EntitySet<BatchTestCustomer>("BatchTestCustomers");
                routes.Filter().OrderBy();
                routes.MapODataServiceRoute("odata", "odata", builder.GetEdmModel());
            }))
            using (HttpClient client = server.CreateClient())
            using (HttpResponseMessage response = await client.GetAsync("/odata/BatchTestCustomers?" + query.Replace(" ", "%20")))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }

        [Theory]
        [InlineData("$orderby", 6, HttpStatusCode.BadRequest)]
        [InlineData("$orderby", 7, HttpStatusCode.BadRequest)]
        [InlineData("$orderby", 20, HttpStatusCode.BadRequest)]
        [InlineData("$filter", 6, HttpStatusCode.OK)]
        [InlineData("$filter", 7, HttpStatusCode.BadRequest)]
        public async Task ControllerEnforcesBranchingAliasExpansionBudget(string option, int depth, HttpStatusCode expectedStatus)
        {
            var parts = new List<string> { option + "=" + (option == "$filter" ? "@p0 gt 0" : "@p0") };
            for (int i = 0; i < depth - 1; i++)
            {
                parts.Add("@p" + i + "=@p" + (i + 1) + " add @p" + (i + 1));
            }
            parts.Add("@p" + (depth - 1) + "=Id");
            using (TestServer server = TestServerFactory.Create(new[] { typeof(BatchTestCustomersController) }, routes =>
            {
                var builder = ODataConventionModelBuilderFactory.Create(routes);
                builder.EntitySet<BatchTestCustomer>("BatchTestCustomers");
                routes.Filter().OrderBy();
                routes.MapODataServiceRoute("odata", "odata", builder.GetEdmModel());
            }))
            using (HttpClient client = server.CreateClient())
            using (HttpResponseMessage response = await client.GetAsync("/odata/BatchTestCustomers?" + string.Join("&", parts).Replace(" ", "%20")))
            {
                Assert.True(expectedStatus == response.StatusCode, await response.Content.ReadAsStringAsync());
                if (expectedStatus == HttpStatusCode.BadRequest)
                {
                    string body = await response.Content.ReadAsStringAsync();
                    if (option == "$orderby" && depth == 6)
                    {
                        Assert.Contains("Only ordering by properties is supported", body);
                        Assert.DoesNotContain("The parameter alias expansion count exceeds", body);
                    }
                    else
                    {
                        Assert.Contains("The parameter alias expansion count exceeds the maximum allowed value of '100'.", body);
                    }
                }
            }
        }

        [Fact]
        public async Task ControllerRejectsCombinedBranchingAliasesBeyondBudget()
        {
            var parts = new List<string> { "$orderby=@a0,@b0" };
            foreach (string prefix in new[] { "a", "b" })
            {
                for (int i = 0; i < 5; i++)
                {
                    parts.Add("@" + prefix + i + "=@" + prefix + (i + 1) + " add @" + prefix + (i + 1));
                }
                parts.Add("@" + prefix + "5=Id");
            }
            using (TestServer server = TestServerFactory.Create(new[] { typeof(BatchTestCustomersController) }, routes =>
            {
                var builder = ODataConventionModelBuilderFactory.Create(routes);
                builder.EntitySet<BatchTestCustomer>("BatchTestCustomers");
                routes.Filter().OrderBy();
                routes.MapODataServiceRoute("odata", "odata", builder.GetEdmModel());
            }))
            using (HttpClient client = server.CreateClient())
            using (HttpResponseMessage response = await client.GetAsync("/odata/BatchTestCustomers?" + string.Join("&", parts).Replace(" ", "%20")))
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Contains("The parameter alias expansion count exceeds the maximum allowed value of '100'.", await response.Content.ReadAsStringAsync());
            }
        }

        [Theory]
        [InlineData(50, HttpStatusCode.OK)]
        [InlineData(51, HttpStatusCode.BadRequest)]
        public async Task ControllerSharesAliasBudgetAcrossOrderByClauses(int secondLength, HttpStatusCode expectedStatus)
        {
            var parts = new List<string> { "$orderby=@a0,@b0" };
            foreach (string prefix in new[] { "a", "b" })
            {
                int length = prefix == "a" ? 50 : secondLength;
                for (int i = 0; i < length - 1; i++)
                {
                    parts.Add("@" + prefix + i + "=@" + prefix + (i + 1));
                }
                parts.Add("@" + prefix + (length - 1) + "=" + (prefix == "a" ? "Id" : "Name"));
            }
            using (TestServer server = TestServerFactory.Create(new[] { typeof(BatchTestCustomersController) }, routes =>
            {
                var builder = ODataConventionModelBuilderFactory.Create(routes);
                builder.EntitySet<BatchTestCustomer>("BatchTestCustomers");
                routes.Filter().OrderBy();
                routes.MapODataServiceRoute("odata", "odata", builder.GetEdmModel());
            }))
            using (HttpClient client = server.CreateClient())
            using (HttpResponseMessage response = await client.GetAsync("/odata/BatchTestCustomers?" + string.Join("&", parts)))
            {
                Assert.Equal(expectedStatus, response.StatusCode);
                if (expectedStatus == HttpStatusCode.BadRequest)
                {
                    Assert.Contains("The parameter alias expansion count exceeds the maximum allowed value of '100'.", await response.Content.ReadAsStringAsync());
                }
            }
        }

        [Fact]
        public async Task ControllerAcceptsAliasRequestAfterRejectingAnEarlierRequest()
        {
            var parts = new List<string> { "$orderby=@p0" };
            for (int i = 0; i < 6; i++)
            {
                parts.Add("@p" + i + "=@p" + (i + 1) + " add @p" + (i + 1));
            }
            parts.Add("@p6=Id");
            using (TestServer server = TestServerFactory.Create(new[] { typeof(BatchTestCustomersController) }, routes =>
            {
                var builder = ODataConventionModelBuilderFactory.Create(routes);
                builder.EntitySet<BatchTestCustomer>("BatchTestCustomers");
                routes.Filter().OrderBy();
                routes.MapODataServiceRoute("odata", "odata", builder.GetEdmModel());
            }))
            using (HttpClient client = server.CreateClient())
            {
                using (HttpResponseMessage response = await client.GetAsync("/odata/BatchTestCustomers?" + string.Join("&", parts).Replace(" ", "%20")))
                {
                    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                }
                using (HttpResponseMessage response = await client.GetAsync("/odata/BatchTestCustomers?$orderby=@p0&@p0=Id"))
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                }
            }
        }
    }
}
