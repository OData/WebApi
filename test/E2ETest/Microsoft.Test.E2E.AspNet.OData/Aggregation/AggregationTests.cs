//-----------------------------------------------------------------------------
// <copyright file="AggregationTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved. 
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.OData.Edm;
using Microsoft.Test.E2E.AspNet.OData.Common.Execution;
using Microsoft.Test.E2E.AspNet.OData.Common.Extensions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.Test.E2E.AspNet.OData.Aggregation
{
    public class AggregationTestsEFClassic: AggregationTests
    {
        public AggregationTestsEFClassic(WebHostTestFixture fixture)
            : base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.AddControllers(typeof(CustomersController));
            base.UpdateConfiguration(configuration);
        }

        [Theory]
        [InlineData("?$apply=groupby((Name), aggregate(Order/Price with Custom.StdDev as PriceStdDev))")]
        [InlineData("?$apply=groupby((Address/Name), aggregate(Id with Custom.StdDev as IdStdDev))")]
        [InlineData("?$apply=groupby((Order/Name), aggregate(Id with Custom.StdDev as IdStdDev))")]
        public async Task CustomAggregateStdDevWorks(string query)
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + query,
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

#if NETCORE
    public class AggregationTestsEFCoreInMemory : AggregationTests
    {
        public AggregationTestsEFCoreInMemory(WebHostTestFixture fixture)
            : base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.AddControllers(typeof(CoreCustomersController<AggregationContextCoreInMemory>));
            base.UpdateConfiguration(configuration);
        }
    }

    public class AggregationTestsEFCoreSql : AggregationTests
    {
        public AggregationTestsEFCoreSql(WebHostTestFixture fixture)
            : base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.AddControllers(typeof(CoreCustomersController<AggregationContextCoreSql>));
            base.UpdateConfiguration(configuration);
        }
    }
#endif


#if !NETCORE
    public class LinqToSqlAggregationTests : WebHostTestBase
    {
        protected string AggregationTestBaseUrl => "{0}/aggregation/Customers";

        public LinqToSqlAggregationTests(WebHostTestFixture fixture)
            : base(fixture)
        {
        }


        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {

            configuration.AddControllers(typeof(LinqToSqlCustomersController));
            configuration.JsonReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore;
            configuration.Count().Filter().OrderBy().Expand().MaxTop(null);
            configuration.MapODataServiceRoute("aggregation", "aggregation",
                AggregationEdmModel.GetEdmModel(configuration));
        }

        [Fact]
        public async Task ApplyThrows()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=aggregate($count as Count)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("$apply query options not supported for LINQ to SQL providers",result);
        }
    }
#endif

    public abstract class AggregationTests : WebHostTestBase
    {
        protected string AggregationTestBaseUrl => "{0}/aggregation/Customers";

        public AggregationTests(WebHostTestFixture fixture)
            :base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.JsonReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore;
            configuration.Count().Filter().OrderBy().Expand().MaxTop(null);
            configuration.MapODataServiceRoute("aggregation", "aggregation",
                AggregationEdmModel.GetEdmModel(configuration));
        }

        [Fact]
        public async Task AggregateBranchesPreserveProviderTranslationAndAliasAccess()
        {
            using (HttpClient client = new HttpClient())
            using (HttpResponseMessage response = await client.GetAsync(string.Format(AggregationTestBaseUrl, BaseAddress) + "?$apply=aggregate(Id with sum as A0,Id with min as A1,Order/Price with max as A2,Id with average as A3,$count as A4,Order/Price with min as A5,Order/Price with average as A6)/filter(A0 eq 55 and A3 eq 5.5 and A6 eq 450)&$orderby=A2&$filter=A1 eq 1 and A4 eq 10 and A5 eq 0"))
            {
                string text = await response.Content.ReadAsStringAsync();
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var row = Assert.Single((JArray)JObject.Parse(text)["value"]);
                decimal[] expected = { 55m, 1m, 900m, 5.5m, 10m, 0m, 450m };
                for (int i = 0; i < 7; i++)
                {
                    Assert.Equal(expected[i], (decimal)row["A" + i]);
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task GroupedAggregateBranchesPreserveProviderTranslationAndAliasAccess(bool filtered)
        {
            string apply = "groupby((Name),aggregate(Id with sum as A0,Id with min as A1,Order/Price with max as A2,Id with average as A3,$count as A4,Order/Price with min as A5,Order/Price with average as A6,Id with max as A7,Order/Price with sum as A8,Id with average as A9))";
            if (filtered)
            {
                apply += "/filter(A0 ge 20 and A3 ge 5 and A6 eq 500)";
            }

            string query = "?$apply=" + apply + "&$orderby=A2 desc";
            if (filtered)
            {
                query += "&$filter=A1 gt 0 and A4 ge 4 and A5 ge 100";
            }

            using (HttpClient client = new HttpClient())
            using (HttpResponseMessage response = await client.GetAsync(string.Format(AggregationTestBaseUrl, BaseAddress) + query))
            {
                string text = await response.Content.ReadAsStringAsync();
                Assert.True(response.IsSuccessStatusCode, text);
                JArray rows = Assert.IsType<JArray>(JObject.Parse(text)["value"]);
                Assert.Equal(filtered ? 2 : 3, rows.Count);
                string[] names = { "Customer1", "Customer0", null };
                decimal[][] expected =
                {
                    new decimal[] { 25m, 1m, 900m, 5m, 5m, 100m, 500m, 9m, 2500m, 5m },
                    new decimal[] { 20m, 2m, 800m, 5m, 4m, 200m, 500m, 8m, 2000m, 5m },
                    new decimal[] { 10m, 10m, 0m, 10m, 1m, 0m, 0m, 10m, 0m, 10m }
                };
                for (int row = 0; row < rows.Count; row++)
                {
                    Assert.Equal(names[row], (string)rows[row]["Name"]);
                    for (int alias = 0; alias < 10; alias++)
                    {
                        Assert.Equal(expected[row][alias], (decimal)rows[row]["A" + alias]);
                    }
                }
            }

            if (!filtered)
            {
                string nestedApply = "groupby((Id,Name,Order/Name,Address/Street),aggregate($count as Rows))";
                using (HttpClient client = new HttpClient())
                using (HttpResponseMessage response = await client.GetAsync(string.Format(AggregationTestBaseUrl, BaseAddress) + "?$apply=" + Uri.EscapeDataString(nestedApply) + "&$filter=Id eq 2 and Order/Name eq 'Order0' and Address/Street eq 'Street0'"))
                {
                    string text = await response.Content.ReadAsStringAsync();
                    Assert.True(response.IsSuccessStatusCode, text);
                    JToken row = Assert.Single(Assert.IsType<JArray>(JObject.Parse(text)["value"]));
                    Assert.Equal(2, (int)row["Id"]);
                    Assert.Equal("Customer0", (string)row["Name"]);
                    Assert.Equal("Order0", (string)row["Order"]["Name"]);
                    Assert.Equal("Street0", (string)row["Address"]["Street"]);
                    Assert.Equal(1, (int)row["Rows"]);
                }
            }
        }

#region "SQL logging"
        public static async Task CleanUpSQlCommandsLog(string BaseAddress)
        {
            string queryUrl = $"{BaseAddress}/aggregation/CleanCommands()";

            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            HttpClient client = new HttpClient();
            HttpResponseMessage response = await client.SendAsync(request);
        }

        public async Task<string> GetLastSQLCommand(string BaseAddress)
        {
            string queryUrl = $"{BaseAddress}/aggregation/GetLastCommand()";

            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            HttpClient client = new HttpClient();
            HttpResponseMessage response = await client.SendAsync(request);
            var lastCommandResponse = await response.Content.ReadAsStringAsync();
            return  (string)JObject.Parse(lastCommandResponse)["value"];
        }
#endregion

        [Fact]
        public async Task AggregateNavigationPropertyWorks()
        {
            // Arrange
            try
            {
                await CleanUpSQlCommandsLog(BaseAddress);

                string queryUrl =
                    string.Format(
                        AggregationTestBaseUrl + "?$apply=groupby((Name), aggregate(Order/Price with sum as TotalPrice))&$orderby=TotalPrice",
                        BaseAddress);
                HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
                request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
                HttpClient client = new HttpClient();

                // Act
                HttpResponseMessage response = await client.SendAsync(request);

                // Assert
                var result = await response.Content.ReadAsObject<JObject>();
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                var results = result["value"] as JArray;
                Assert.Equal(3, results.Count);
                Assert.Equal("0", results[0]["TotalPrice"].ToString());
                Assert.Equal(JValue.CreateNull(), results[0]["Name"]);
                Assert.Equal("2000", results[1]["TotalPrice"].ToString());
                Assert.Equal("Customer0", results[1]["Name"].ToString());
                Assert.Equal("2500", results[2]["TotalPrice"].ToString());
                Assert.Equal("Customer1", results[2]["Name"].ToString());

                string lastCommand = await GetLastSQLCommand(BaseAddress);
                if (lastCommand != "")
                {
                    // Only one join with Customers table
                    var num = Regex.Matches(lastCommand, @"\[Customers]").Count;
                    Assert.True(num == 1, $"More than one Customers table reference in the output {lastCommand}");
                }
            }
            finally
            {
                await CleanUpSQlCommandsLog(BaseAddress);
            }
        }

        [Fact]
        public async Task GroupByNavigationPropertyWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=groupby((Order/Name), aggregate(Id with sum as TotalId))&$orderby=TotalId desc",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadAsObject<JObject>();
            var results = result["value"] as JArray;
            Assert.Equal(2, results.Count);
            Assert.Equal("30", results[0]["TotalId"].ToString());
            Assert.Equal("25", results[1]["TotalId"].ToString());
            var order0 = results[0]["Order"] as JObject;
            var order1 = results[1]["Order"] as JObject;
            Assert.Equal("Order0", order0["Name"].ToString());
            Assert.Equal("Order1", order1["Name"].ToString());
        }

        [Fact]
        public async Task GroupByNavigationPropertyWithComputeWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=groupby((Order/Name), aggregate(Id with sum as TotalId))/compute(TotalId add TotalId as DoubleId)&$orderby=Order/Name",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert

            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Equal(2, results.Count);
            Assert.Equal("30", results[0]["TotalId"].ToString());
            Assert.Equal("25", results[1]["TotalId"].ToString());
            Assert.Equal("60", results[0]["DoubleId"].ToString());
            Assert.Equal("50", results[1]["DoubleId"].ToString());
            var order0 = results[0]["Order"] as JObject;
            var order1 = results[1]["Order"] as JObject;
            Assert.Equal("Order0", order0["Name"].ToString());
            Assert.Equal("Order1", order1["Name"].ToString());
        }

        [Fact]
        public async Task GroupByEnumPropertyWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=groupby((Bucket))&$orderby=Bucket",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Equal(3, results.Count);
            Assert.Equal(JValue.CreateNull(), results[0]["Bucket"]);
            Assert.Equal("Small", results[1]["Bucket"].ToString());
            Assert.Equal("Big", results[2]["Bucket"].ToString());
        }

        [Fact]
        public async Task GroupByComplexPropertyWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=groupby((Address/Name), aggregate(Id with sum as TotalId))&$orderby=TotalId",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadAsObject<JObject>();
            var results = result["value"] as JArray;
            Assert.Equal(2, results.Count);
            Assert.Equal("20", results[0]["TotalId"].ToString());
            Assert.Equal("35", results[1]["TotalId"].ToString());
            var address0 = results[0]["Address"] as JObject;
            var address1 = results[1]["Address"] as JObject;
            Assert.Equal("City0", address0["Name"].ToString());
            Assert.Equal("City1", address1["Name"].ToString());
        }

        [Fact]
        public async Task GroupByMultipleNestedPropertiesWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=groupby((Order/Name, Address/Street), aggregate(Id with sum as TotalId))&$orderby=TotalId",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Equal(3, results.Count);
            Assert.Equal("10", results[0]["TotalId"].ToString());
            Assert.Equal("20", results[1]["TotalId"].ToString());
            Assert.Equal("25", results[2]["TotalId"].ToString());
            var order0 = results[0]["Order"] as JObject;
            var order1 = results[1]["Order"] as JObject;
            var order2 = results[2]["Order"] as JObject;
            Assert.Equal("Order0", order0["Name"].ToString());
            Assert.Equal("Order0", order1["Name"].ToString());
            Assert.Equal("Order1", order2["Name"].ToString());
        }

        [Fact]
        public async Task AggregateWithCastWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl +
                    "?$apply=aggregate(cast(Order/Price, Edm.Decimal) with sum as TotalAmount)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Single(results);
            Assert.Equal("4500", results[0]["TotalAmount"].ToString());
        }

        [Fact]
        public async Task AggregateWithConstantWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl +
                    "?$apply=aggregate(Order/Price div 10 with sum as TotalAmount)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Single(results);
            Assert.Equal("450", results[0]["TotalAmount"].ToString());
        }

        [Fact]
        public async Task AggregateAggregatedPropertyWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl +
                    "?$apply=groupby((Name), aggregate(Order/Price with sum as TotalPrice))/aggregate(TotalPrice with sum as TotalAmount)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Single(results);
            Assert.Equal("4500", results[0]["TotalAmount"].ToString());
        }

        [Fact]
        public async Task AggregateAggregatedWitCastPropertyWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl +
                    "?$apply=groupby((Name), aggregate(cast(Order/Price, Edm.Int64) with sum as TotalPrice))/aggregate(cast(TotalPrice, Edm.Decimal) with sum as TotalAmount)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Single(results);
            Assert.Equal("4500", results[0]["TotalAmount"].ToString());
        }

        [Fact]
        public async Task AggregateVirtualCountWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=aggregate($count as Count)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            JObject json = JObject.Parse(await response.Content.ReadAsStringAsync());
            JToken value = json["value"].Children().First();

            var anonymousResponse = new { Count = 0 };
            var responseObj = JsonConvert.DeserializeAnonymousType(value.ToString(), anonymousResponse);

            Assert.Equal(10, responseObj.Count);
        }

        [Fact]
        public async Task GroupByVirtualCountWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=filter(Name ne null)/groupby((Name), aggregate($count as Count))",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            JObject json = JObject.Parse(await response.Content.ReadAsStringAsync());
            IList<JToken> value = json["value"].Children().ToList();

            var responseObj = new { Name = "", Count = 0 };
            var dict = value
                .Select(x => JsonConvert.DeserializeAnonymousType(x.ToString(), responseObj))
                .ToDictionary(x => x.Name);

            dict.TryGetValue("Customer1", out responseObj);
            Assert.Equal(5, responseObj.Count);

            dict.TryGetValue("Customer0", out responseObj);
            Assert.Equal(4, responseObj.Count);
        }


        [Fact]
        public async Task AggregateAggregatedWithGRoupByPropertyWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl +
                    "?$apply=groupby((Name), aggregate(Order/Price with sum as TotalPrice))/groupby((Name),aggregate(TotalPrice with sum as TotalAmount))&$orderby=TotalAmount",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert

            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Equal(3, results.Count);
            Assert.Equal("0", results[0]["TotalAmount"].ToString());
            Assert.Equal("2000", results[1]["TotalAmount"].ToString());
            Assert.Equal("2500", results[2]["TotalAmount"].ToString());
            Assert.Equal(JValue.CreateNull(), results[0]["Name"]);
            Assert.Equal("Customer0", results[1]["Name"].ToString());
            Assert.Equal("Customer1", results[2]["Name"].ToString());
        }

        [Theory]
        [InlineData("?$apply=groupby((Name), aggregate(Order/Price with sum as TotalPrice))" +
                    "/filter(TotalPrice ge 2001)")]
        [InlineData("?$apply=groupby((Address/Name), aggregate(Id with sum as TotalId))" +
                    "/filter(Address/Name ne 'City1')")]
        [InlineData("?$apply=groupby((Order/Name), aggregate(Id with sum as TotalId))" +
                    "/filter(Order/Name ne 'Order0')")]
        [InlineData("?$apply=groupby((Order/Name), aggregate(Id with sum as TotalId))" +
                    "/filter(Order/Name ne 'Order0')&$orderby=Order/Name")]
        [InlineData("?$apply=groupby((Order/Name), aggregate(Id with sum as TotalId))" +
                    "&$filter=Order/Name ne 'Order0'&$orderby=Order/Name")]
        public async Task FilterWorks(string query)
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + query,
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Single(results);
        }

        [Theory]
        [InlineData("?$apply=groupby((Name), aggregate(Order/Price with Custom.Sum as PriceStdDev))")]
        [InlineData("?$apply=groupby((Address/Name), aggregate(Id with Custom.OtherMethod as IdStdDev))")]
        [InlineData("?$apply=groupby((Order/Name), aggregate(Id with Custom.YetAnotherMethod as IdStdDev))")]
        public async Task CustomAggregateNotDefinedHaveAppropriateAnswer(string query)
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + query,
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Theory]
        [InlineData("?$apply=groupby((Name), aggregate(Order/Price with StdDev as PriceStdDev))")]
        [InlineData("?$apply=groupby((Address/Name), aggregate(Id with OtherMethod as IdStdDev))")]
        [InlineData("?$apply=groupby((Order/Name), aggregate(Id with YetAnotherMethod as IdStdDev))")]
        public async Task MethodsNotDefinedHaveAppropriateAnswer(string query)
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + query,
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Theory]
        [InlineData("?$apply=aggregate(Order/Price with sum as Result)", "4500")]
        [InlineData("?$apply=aggregate(Order/Price with min as Result)", "0")]
        [InlineData("?$apply=aggregate(Order/Price with max as Result)", "900")]
        [InlineData("?$apply=aggregate(Order/Price with average as Result)", "450")]
        [InlineData("?$apply=aggregate(Order/Price with countdistinct as Result)", "10")]
        [InlineData("?$apply=aggregate(Order/Price with countdistinct as Result)&$orderby=Result", "10")]
        public async Task AggregateMethodWorks(string query, string expectedResult)
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + query,
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var results = result["value"] as JArray;
            Assert.Single(results);
            Assert.Equal(expectedResult, results[0]["Result"].ToString());
        }

        [Fact]
        public async Task ComputeAfterAggregateWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl +
                    "?$apply=aggregate(cast(Order/Price, Edm.Decimal) with sum as TotalAmount)"
                    + "/compute(TotalAmount mul 2 as DoubleAmount)",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert

            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Single(results);
            Assert.Equal("4500", results[0]["TotalAmount"].ToString());
            Assert.Equal("9000", results[0]["DoubleAmount"].ToString());
        }

        [Fact]
        public async Task ComputeAfterGroupByWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=groupby((Name), aggregate(Order/Price with sum as TotalAmount))"
                    + "/filter(Name ne null)/compute(TotalAmount mul 2 as DoubleAmount, length(Name) as NameLen)"
                    + "&$orderby=TotalAmount",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var results = result["value"] as JArray;
            Assert.Equal(2, results.Count);
            Assert.Equal("2000", results[0]["TotalAmount"].ToString());
            Assert.Equal("4000", results[0]["DoubleAmount"].ToString());
            Assert.Equal("9", results[0]["NameLen"].ToString());
            Assert.Equal("Customer0", results[0]["Name"].ToString());
            Assert.Equal("2500", results[1]["TotalAmount"].ToString());
            Assert.Equal("5000", results[1]["DoubleAmount"].ToString());
            Assert.Equal("9", results[1]["NameLen"].ToString());
            Assert.Equal("Customer1", results[1]["Name"].ToString());
        }

        [Fact]
        public async Task ComputeBeforeGroupByWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=filter(Name ne null)/compute(length(Name) as NameLen)/groupby((Name), aggregate(Id with sum as TotalId, NameLen with max as NameLen))"
                    + "&$orderby=TotalId",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var results = result["value"] as JArray;
            Assert.Equal(2, results.Count);
            Assert.Equal("20", results[0]["TotalId"].ToString());
            Assert.Equal("9", results[0]["NameLen"].ToString());
            Assert.Equal("Customer0", results[0]["Name"].ToString());
            Assert.Equal("25", results[1]["TotalId"].ToString());
            Assert.Equal("9", results[1]["NameLen"].ToString());
            Assert.Equal("Customer1", results[1]["Name"].ToString());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(8)]
        [InlineData(32)]
        public async Task ComputeChainPreservesNamesAndQueryComposition(int depth)
        {
            string apply = string.Join("/", Enumerable.Range(0, depth).Select(i => "compute(" + (i == 0 ? "Id" : "C" + (i - 1)) + " add 1 as C" + i + ")"));
            string property = depth == 0 ? "Id" : "C" + (depth - 1);
            string query = (depth == 0 ? "?" : "?$apply=" + apply + "&") + "$filter=" + property + " ge " + (8 + depth) + "&$count=true&$format=json";
            using (HttpClient client = new HttpClient())
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, string.Format(AggregationTestBaseUrl + query, BaseAddress)))
            {
                request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
                using (HttpResponseMessage response = await client.SendAsync(request))
                {
                    Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
                    JObject result = await response.Content.ReadAsObject<JObject>();
                    JArray rows = Assert.IsType<JArray>(result["value"]);
                    Assert.Equal(3, (int)result["@odata.count"]);
                    Assert.Equal(3, rows.Count);
                    for (int row = 0; row < rows.Count; row++)
                    {
                        int id = (int)rows[row]["Id"];
                        Assert.InRange(id, 8, 10);
                        for (int i = 0; i < depth; i++)
                        {
                            Assert.Equal(id + i + 1, (int)rows[row]["C" + i]);
                        }
                    }
                }
            }
        }

        [Fact]
        public async Task ComputeWorks()
        {
            // Arrange
            string queryUrl =
                string.Format(
                    AggregationTestBaseUrl + "?$apply=compute(length(Name) as NameLen)&$filter=Name ne null",
                    BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = client.SendAsync(request).Result;

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var results = result["value"] as JArray;
            Assert.Equal(9, results.Count);
            foreach (var customer in results)
            {
                Assert.NotNull(customer["Id"]);
                var name = customer["Name"]?.ToString();
                if (JValue.CreateNull().Equals(customer["Name"]))
                {
                    Assert.Equal(JValue.CreateNull(), customer["NameLen"]);
                }
                else
                {
                    Assert.Equal(customer["Name"].ToString().Length.ToString(), customer["NameLen"].ToString());
                }
            }
        }
    }

    public class NestedComplexPropertyAggregationTests : WebHostTestBase
    {
        private string AggregationTestBaseUrl => "{0}/aggregation/Employees";

        public NestedComplexPropertyAggregationTests(WebHostTestFixture fixture)
            : base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.AddControllers(typeof(EmployeesController));

            configuration.JsonReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore;
            configuration.Select().Filter().OrderBy().Expand().Count().SkipToken().MaxTop(null);

            var builder = configuration.CreateConventionModelBuilder();
            builder.EntitySet<Employee>("Employees");

            configuration.MapODataServiceRoute("aggregation", "aggregation",
                builder.GetEdmModel());
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(7)]
        [InlineData(15)]
        public async Task AggregateBranchesPreserveEveryAliasAndFollowOnAccess(int count)
        {
            string aggregates = string.Join(",", Enumerable.Range(0, count).Select(i => "Id with sum as A" + i));
            string apply = "aggregate(" + aggregates + ")/filter(A0 eq 6)";
            using (HttpClient client = new HttpClient())
            using (HttpResponseMessage response = await client.GetAsync(string.Format(AggregationTestBaseUrl, BaseAddress) + "?$apply=" + Uri.EscapeDataString(apply) + "&$filter=A" + (count - 1) + "%20eq%206&$orderby=A" + (count / 2)))
            {
                string text = await response.Content.ReadAsStringAsync();
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var row = Assert.Single((JArray)JObject.Parse(text)["value"]);
                for (int i = 0; i < count; i++)
                {
                    Assert.Equal(6, (int)row["A" + i]);
                }
            }
        }

        [Fact]
        public async Task GroupByComplexProperty()
        {
            // Arrange
            string queryUrl = string.Format(
                AggregationTestBaseUrl + "?$apply=groupby((NextOfKin/Name))",
                BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Equal(3, results.Count);
            Assert.Equal("NoK 1", (results[0]["NextOfKin"] as JObject)["Name"].ToString());
            Assert.Equal("NoK 2", (results[1]["NextOfKin"] as JObject)["Name"].ToString());
            Assert.Equal("NoK 3", (results[2]["NextOfKin"] as JObject)["Name"].ToString());
        }

        [Fact]
        public async Task GroupByNestedComplexProperty()
        {
            // Arrange
            string queryUrl = string.Format(
                AggregationTestBaseUrl + "?$apply=groupby((NextOfKin/PhysicalAddress/City))",
                BaseAddress);
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json;odata.metadata=none"));
            HttpClient client = new HttpClient();

            // Act
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            var result = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var results = result["value"] as JArray;
            Assert.Equal(2, results.Count);
            Assert.Equal("Redmond", ((results[0]["NextOfKin"] as JObject)["PhysicalAddress"] as JObject)["City"].ToString());
            Assert.Equal("Nairobi", ((results[1]["NextOfKin"] as JObject)["PhysicalAddress"] as JObject)["City"].ToString());
        }
    }

    public class OpenTypeAggregationTests : WebHostTestBase
    {
        public OpenTypeAggregationTests(WebHostTestFixture fixture)
            : base(fixture)
        {
        }

        protected override void UpdateConfiguration(WebRouteConfiguration configuration)
        {
            configuration.AddControllers(typeof(OpenAggregationProductsController));
            configuration.Count().Filter().OrderBy().Expand().MaxTop(null);
            configuration.MapODataServiceRoute("openaggregation", "openaggregation", GetEdmModel(configuration));
        }

        protected static IEdmModel GetEdmModel(WebRouteConfiguration configuration)
        {
            var builder = configuration.CreateConventionModelBuilder();
            builder.EntitySet<OpenAggregationProduct>("OpenAggregationProducts");
            return builder.GetEdmModel();
        }

        // On an open type, $apply=groupby over a property that is not declared in the EDM model resolves
        // the name from the dynamic property container, not from a same-named CLR property that was
        // excluded from the model.
        [Fact]
        public async Task GroupByOpenType_UndeclaredClrProperty_ResolvesFromDynamicContainer()
        {
            // Arrange
            string requestUri = this.BaseAddress +
                "/openaggregation/OpenAggregationProducts?$apply=groupby((SupplierRegion), aggregate($count as Count))";
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);

            // Act
            HttpResponseMessage response = await this.Client.SendAsync(request);
            string body = await response.Content.ReadAsStringAsync();

            // Assert
            Assert.True(HttpStatusCode.OK == response.StatusCode, $"Status={response.StatusCode}, Body={body}");

            JToken parsed = JToken.Parse(body);
            JArray groups = (parsed as JArray) ?? (parsed["value"] as JArray);
            Assert.True(groups != null, $"Could not find groups array. Body={body}");

            // SupplierRegion is not present as a dynamic (open) property on any row, so grouping resolves
            // it from the (empty) container -> a single null-keyed group covering all three rows.
            Assert.True(groups.Count == 1, $"Expected a single group, got {groups.Count}. Body={body}");
            Assert.Equal(3, (groups[0] as JObject)["Count"].ToObject<int>());

            JToken regionToken = (groups[0] as JObject)["SupplierRegion"];
            Assert.True(regionToken == null || regionToken.Type == JTokenType.Null, $"Unexpected SupplierRegion value: {regionToken}. Body={body}");

            // The excluded CLR member values are not part of the model, so they do not appear in the result.
            Assert.DoesNotContain("Region-A", body);
            Assert.DoesNotContain("Region-B", body);
            Assert.DoesNotContain("Region-C", body);
        }
    }
}
