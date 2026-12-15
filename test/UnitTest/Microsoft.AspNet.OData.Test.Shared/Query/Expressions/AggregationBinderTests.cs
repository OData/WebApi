//-----------------------------------------------------------------------------
// <copyright file="AggregationBinderTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved. 
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNet.OData.Builder;
using Microsoft.AspNet.OData.Interfaces;
using Microsoft.AspNet.OData.Query;
using Microsoft.AspNet.OData.Query.Expressions;
using Microsoft.AspNet.OData.Test.Abstraction;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Microsoft.OData.UriParser.Aggregation;
using Moq;
using Xunit;

namespace Microsoft.AspNet.OData.Test.Query.Expressions
{
    public class AggregationBinderTests
    {
        private static readonly Uri _serviceBaseUri = new Uri("http://server/service/");

        private static Dictionary<Type, IEdmModel> _modelCache = new Dictionary<Type, IEdmModel>();

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(15)]
        [InlineData(16)]
        [InlineData(127)]
        public void ProjectionPreservesValuesAndOrderWithBalancedDepth(int count)
        {
            var properties = new List<NamedPropertyExpression>();
            for (int i = 0; i < count; i++)
            {
                properties.Add(new NamedPropertyExpression(Expression.Constant("P" + i), Expression.Constant(i, typeof(object))));
            }

            var expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
            if (count == 0)
            {
                Assert.Null(expression);
                return;
            }

            var container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
            var values = container.ToDictionary(new IdentityPropertyMapper());
            Assert.Equal(Enumerable.Range(0, count).Reverse().Select(i => "P" + i), values.Keys);
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(i, values["P" + i]);
                var parameter = Expression.Parameter(typeof(AggregationPropertyContainer), "container");
                var access = AggregationPropertyContainer.CreatePropertyAccess(parameter, i, count);
                var read = Expression.Lambda<Func<AggregationPropertyContainer, object>>(Expression.Property(access, "Value"), parameter).Compile();
                Assert.Equal(i, read(container));
            }

            var pending = new Stack<KeyValuePair<MemberInitExpression, int>>();
            pending.Push(new KeyValuePair<MemberInitExpression, int>(Assert.IsType<MemberInitExpression>(expression), 1));
            int depth = 0;
            while (pending.Count != 0)
            {
                var node = pending.Pop();
                depth = Math.Max(depth, node.Value);
                foreach (var binding in node.Key.Bindings.OfType<MemberAssignment>())
                {
                    if (binding.Expression is MemberInitExpression child)
                    {
                        pending.Push(new KeyValuePair<MemberInitExpression, int>(child, node.Value + 1));
                    }
                }
            }

            int maximumDepth = 0;
            for (int remaining = count; remaining != 0; remaining /= 2)
            {
                maximumDepth++;
            }

            Assert.True(depth <= maximumDepth, $"Depth {depth} exceeds {maximumDepth} for {count} properties.");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        [InlineData(15)]
        [InlineData(16)]
        [InlineData(17)]
        [InlineData(127)]
        [InlineData(128)]
        [InlineData(255)]
        [InlineData(256)]
        [InlineData(511)]
        public void EnumeratedPropertyAccessesMatchIndexedAccessesAndShareEdges(int count)
        {
            ParameterExpression container = Expression.Parameter(typeof(AggregationPropertyContainer), "container");
            Expression[] accesses = AggregationPropertyContainer.EnumeratePropertyAccesses(container, count).ToArray();

            Assert.Equal(count, accesses.Length);
            var edges = new HashSet<Expression>();
            for (int position = 0; position < accesses.Length; position++)
            {
                Expression expected = AggregationPropertyContainer.CreatePropertyAccess(container, count - position - 1, count);
                Assert.Equal(expected.Type, accesses[position].Type);
                Assert.Equal(expected.ToString(), accesses[position].ToString());

                Expression current = accesses[position];
                while (current != container)
                {
                    MemberExpression edge = Assert.IsAssignableFrom<MemberExpression>(current);
                    Assert.True(edge.Member.Name == "Next" || edge.Member.Name == "Next1");
                    edges.Add(edge);
                    current = edge.Expression;
                }
            }

            Assert.Equal(Math.Max(0, count - 1), edges.Count);
        }

        [Fact]
        public void EnumeratedPropertyAccessesCompileMixedValuesAndKeepEnumeratorStateIndependent()
        {
            var properties = new List<NamedPropertyExpression>();
            object[] expected = new object[17];
            for (int i = 0; i < expected.Length; i++)
            {
                Expression value;
                if (i % 4 == 0)
                {
                    expected[i] = new GroupByWrapper { Container = new AggregationPropertyContainer { Name = "Child", Value = i } };
                    value = Expression.Constant(expected[i], typeof(GroupByWrapper));
                }
                else if (i % 4 == 1)
                {
                    expected[i] = DBNull.Value;
                    value = Expression.Constant(DBNull.Value, typeof(object));
                }
                else if (i % 4 == 2)
                {
                    value = Expression.Constant(null, typeof(object));
                }
                else
                {
                    expected[i] = i;
                    value = Expression.Constant(i, typeof(object));
                }

                properties.Add(new NamedPropertyExpression(Expression.Constant("P" + i), value));
            }

            Expression initializer = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
            AggregationPropertyContainer runtimeContainer = Expression.Lambda<Func<AggregationPropertyContainer>>(initializer).Compile()();
            ParameterExpression parameter = Expression.Parameter(typeof(AggregationPropertyContainer), "container");
            IEnumerable<Expression> enumerable = AggregationPropertyContainer.EnumeratePropertyAccesses(parameter, expected.Length);
            using (IEnumerator<Expression> first = enumerable.GetEnumerator())
            using (IEnumerator<Expression> second = enumerable.GetEnumerator())
            {
                Assert.True(first.MoveNext());
                Assert.True(first.MoveNext());
                Assert.True(second.MoveNext());
                Assert.Equal(AggregationPropertyContainer.CreatePropertyAccess(parameter, 15, 17).ToString(), first.Current.ToString());
                Assert.Equal(AggregationPropertyContainer.CreatePropertyAccess(parameter, 16, 17).ToString(), second.Current.ToString());
                Assert.NotSame(first.Current, second.Current);
            }

            IEnumerator<Expression> early = enumerable.GetEnumerator();
            Assert.True(early.MoveNext());
            early.Dispose();

            Expression[] accesses = enumerable.ToArray();
            Assert.Equal(expected.Length, accesses.Length);
            for (int position = 0; position < accesses.Length; position++)
            {
                Expression value = Expression.Property(accesses[position], "Value");
                object actual = Expression.Lambda<Func<AggregationPropertyContainer, object>>(value, parameter).Compile()(runtimeContainer);
                object expectedValue = expected[expected.Length - position - 1];
                if (expectedValue is GroupByWrapper)
                {
                    Assert.Same(expectedValue, actual);
                }
                else
                {
                    Assert.Equal(expectedValue, actual);
                }
            }
        }

        [Fact]
        public void ProjectionPreservesNestedAndNullValuesAcrossBranches()
        {
            var properties = new List<NamedPropertyExpression>();
            for (int i = 0; i < 15; i++)
            {
                Expression value = i % 3 == 0 ? Expression.Constant(new GroupByWrapper { Container = new AggregationPropertyContainer { Name = "Child", Value = i } }) : Expression.Constant(i % 3 == 1 ? DBNull.Value : null, typeof(object));
                properties.Add(new NamedPropertyExpression(Expression.Constant("P" + i), value));
            }

            var expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
            var container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
            var values = container.ToDictionary(new IdentityPropertyMapper());
            Assert.Equal(15, values.Count);
            for (int i = 0; i < 15; i++)
            {
                if (i % 3 == 0)
                {
                    Assert.Equal(i, Assert.IsType<GroupByWrapper>(values["P" + i]).Values["Child"]);
                }
                else
                {
                    Assert.Null(values["P" + i]);
                }
            }

            properties.Add(new NamedPropertyExpression(Expression.Constant("P0"), Expression.Constant(1, typeof(object))));
            expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
            container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
            Assert.Throws<ArgumentException>(() => container.ToDictionary(new IdentityPropertyMapper()));
        }

        [Fact]
        public void FlattenedMemberInitializersPreserveTypesAndProjectionReuse()
        {
            var input = Expression.Parameter(typeof(int), "input");
            var properties = new List<NamedPropertyExpression>();
            var expectedTypes = new Dictionary<string, Type>();
            var expectedValues = new Dictionary<string, object[]>();
            for (int i = 0; i < 16; i++)
            {
                string name = "P" + i;
                Expression value;
                if (i % 2 == 0)
                {
                    Expression[] childValues =
                    {
                        Expression.Add(input, Expression.Constant(i * 10)),
                        Expression.Convert(Expression.Add(input, Expression.Constant(i)), typeof(decimal)),
                        Expression.Constant(null, typeof(string)),
                        Expression.Negate(input)
                    };
                    object[][] childExpected =
                    {
                        new object[] { 1 + i * 10, 2 + i * 10 },
                        new object[] { (decimal)(1 + i), (decimal)(2 + i) },
                        new object[] { null, null },
                        new object[] { -1, -2 }
                    };
                    var children = new List<NamedPropertyExpression>();
                    for (int child = 0; child < childValues.Length; child++)
                    {
                        string childName = "C" + child;
                        children.Add(new NamedPropertyExpression(Expression.Constant(childName), Expression.Convert(childValues[child], typeof(object))));
                        expectedTypes.Add(name + "\\" + childName, childValues[child].Type);
                        expectedValues.Add(name + "\\" + childName, childExpected[child]);
                    }

                    value = Expression.MemberInit(Expression.New(typeof(GroupByWrapper)), Expression.Bind(typeof(GroupByWrapper).GetProperty("GroupByContainer"), AggregationPropertyContainer.CreateNextNamedPropertyContainer(children)));
                    expectedTypes.Add(name, typeof(GroupByWrapper));
                }
                else
                {
                    value = Expression.Convert(Expression.Add(input, Expression.Constant(i * 100)), typeof(object));
                    expectedTypes.Add(name, typeof(int));
                    expectedValues.Add(name, new object[] { 1 + i * 100, 2 + i * 100 });
                }

                properties.Add(new NamedPropertyExpression(Expression.Constant(name), value));
            }

            var body = Expression.MemberInit(Expression.New(typeof(GroupByWrapper)), Expression.Bind(typeof(GroupByWrapper).GetProperty("Container"), AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties)));
            var selector = Expression.Lambda<Func<int, GroupByWrapper>>(body, input);
            Func<int, GroupByWrapper> factory = selector.Compile();
            GroupByWrapper[] rows = { factory(1), factory(2) };
            Assert.NotSame(rows[0], rows[1]);
            for (int i = 0; i < 16; i += 2)
            {
                string name = "P" + i;
                expectedValues.Add(name, new[] { rows[0].Values[name], rows[1].Values[name] });
            }

            IQueryable<GroupByWrapper> query = new[] { 1, 2 }.AsQueryable().Select(selector).Where(wrapper => true);
            var parameter = Expression.Parameter(typeof(GroupByWrapper), "wrapper");
            var model = new EdmModel();
            var settings = new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False };
            var binder = new FilterBinder(settings, WebApiAssembliesResolverFactory.Create(), model);
            binder.BaseQuery = query;
            IDictionary<string, Expression> map = binder.GetFlattenedProperties(parameter);
            Assert.Equal(48, map.Count);
            Assert.Equal(expectedTypes.Keys.OrderBy(name => name), map.Keys.OrderBy(name => name));
            foreach (KeyValuePair<string, Type> expected in expectedTypes)
            {
                Assert.Equal(expected.Value, map[expected.Key].Type);
                var read = Expression.Lambda<Func<GroupByWrapper, object>>(Expression.Convert(map[expected.Key], typeof(object)), parameter).Compile();
                for (int row = 0; row < rows.Length; row++)
                {
                    if (expected.Value == typeof(GroupByWrapper))
                    {
                        Assert.Same(expectedValues[expected.Key][row], read(rows[row]));
                    }
                    else
                    {
                        Assert.Equal(expectedValues[expected.Key][row], read(rows[row]));
                    }
                }
            }

            var pending = new Stack<MemberInitExpression>();
            var bindingsByType = new Dictionary<Type, string[]>();
            pending.Push(body);
            int initializerCount = 0;
            while (pending.Count != 0)
            {
                MemberInitExpression node = pending.Pop();
                if (typeof(AggregationPropertyContainer).IsAssignableFrom(node.Type))
                {
                    initializerCount++;
                    string[] names = node.Bindings.Select(binding => binding.Member.Name).OrderBy(name => name).ToArray();
                    if (bindingsByType.ContainsKey(node.Type))
                    {
                        Assert.Equal(bindingsByType[node.Type], names);
                    }
                    else
                    {
                        bindingsByType.Add(node.Type, names);
                    }
                }

                foreach (MemberAssignment binding in node.Bindings.OfType<MemberAssignment>())
                {
                    MemberInitExpression child = binding.Expression as MemberInitExpression;
                    if (child != null)
                    {
                        pending.Push(child);
                    }
                }
            }

            Assert.Equal(48, initializerCount);
            Assert.Equal(6, bindingsByType.Count);
            var pairs = new Stack<Tuple<AggregationPropertyContainer, AggregationPropertyContainer>>();
            pairs.Push(Tuple.Create(rows[0].Container, rows[1].Container));
            int runtimeCount = 0;
            while (pairs.Count != 0)
            {
                Tuple<AggregationPropertyContainer, AggregationPropertyContainer> pair = pairs.Pop();
                Assert.NotNull(pair.Item1);
                Assert.NotNull(pair.Item2);
                Assert.NotSame(pair.Item1, pair.Item2);
                Assert.Equal(pair.Item1.Name, pair.Item2.Name);
                runtimeCount++;
                if (pair.Item1.Next != null)
                {
                    pairs.Push(Tuple.Create((AggregationPropertyContainer)pair.Item1.Next, (AggregationPropertyContainer)pair.Item2.Next));
                }

                if (pair.Item1.Next1 != null)
                {
                    pairs.Push(Tuple.Create(pair.Item1.Next1, pair.Item2.Next1));
                }

                GroupByWrapper nested = pair.Item1.Value as GroupByWrapper;
                if (nested != null)
                {
                    GroupByWrapper other = Assert.IsType<GroupByWrapper>(pair.Item2.Value);
                    Assert.NotSame(nested, other);
                    pairs.Push(Tuple.Create(nested.GroupByContainer, other.GroupByContainer));
                }
            }

            Assert.Equal(48, runtimeCount);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ProjectionPreservesCrossBranchFailureOrder(bool duplicateFirst)
        {
            string[] names = { "P0", duplicateFirst ? "" : "D", duplicateFirst ? "D" : "", null, "D", "P5", "P6" };
            var properties = new List<NamedPropertyExpression>();
            for (int i = 0; i < names.Length; i++)
            {
                object value = i == 6 ? DBNull.Value : i == 5 ? null : (object)i;
                properties.Add(new NamedPropertyExpression(Expression.Constant(names[i], typeof(string)), Expression.Constant(value, typeof(object))));
            }

            Expression expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
            AggregationPropertyContainer container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
            var visited = new List<string>();
            var mapper = new Mock<IPropertyMapper>();
            mapper.Setup(item => item.MapProperty(It.IsAny<string>())).Returns((string name) =>
            {
                visited.Add(name);
                return name;
            });
            var partial = new Dictionary<string, object> { { "Seed", 42 } };
            if (duplicateFirst)
            {
                Assert.Throws<ArgumentException>(() => container.ToDictionaryCore(partial, mapper.Object, true));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => container.ToDictionaryCore(partial, mapper.Object, true));
            }

            Assert.Equal(new[] { "P6", "P5", "D", duplicateFirst ? "D" : "" }, visited);
            Assert.Equal(4, partial.Count);
            Assert.Equal(42, partial["Seed"]);
            Assert.Null(partial["P6"]);
            Assert.Null(partial["P5"]);
            Assert.Equal(4, partial["D"]);
            Assert.False(partial.ContainsKey("P0"));
            container.Next1.Name = "P2";
            ((AggregationPropertyContainer)container.Next1.Next).Name = "P1";
            visited.Clear();
            Dictionary<string, object> recovered = container.ToDictionary(mapper.Object);
            Assert.Equal(new[] { "P6", "P5", "D", "P2", "P1", "P0" }, visited);
            Assert.Equal(6, recovered.Count);
            Assert.Null(recovered["P6"]);
            Assert.Null(recovered["P5"]);
            Assert.Equal(4, recovered["D"]);
            Assert.Equal(2, recovered["P2"]);
            Assert.Equal(1, recovered["P1"]);
            Assert.Equal(0, recovered["P0"]);
            Assert.Equal(4, partial.Count);
            Assert.Equal(4, partial["D"]);
        }

        [Fact]
        public void SingleGroupBy()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((ProductName))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = ProductName, Value = $it.ProductName, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void MultipleGroupBy()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((ProductName, SupplierID))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new AggregationPropertyContainer() {Name = SupplierID, Value = Convert($it.SupplierID), Next = new LastInChain() {Name = ProductName, Value = $it.ProductName, }, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void NavigationGroupBy()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((Category/CategoryName))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new NestedPropertyLastInChain() {Name = Category, NestedValue = new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = CategoryName, Value = $it.Category.CategoryName, }, }, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void NestedNavigationGroupBy()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((Category/Product/ProductName))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new NestedPropertyLastInChain() {Name = Category, NestedValue = new GroupByWrapper() {GroupByContainer = new NestedPropertyLastInChain() {Name = Product, NestedValue = new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = ProductName, Value = $it.Category.Product.ProductName, }, }, }, }, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void NavigationMultipleGroupBy()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((Category/CategoryName, SupplierAddress/State))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new NestedProperty() {Name = SupplierAddress, NestedValue = new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = State, Value = $it.SupplierAddress.State, }, }, Next = new NestedPropertyLastInChain() {Name = Category, NestedValue = new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = CategoryName, Value = $it.Category.CategoryName, }, }, }, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void NestedNavigationMultipleGroupBy()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((Category/Product/ProductName, Category/Product/UnitPrice))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new NestedPropertyLastInChain() {Name = Category, NestedValue = new GroupByWrapper() {GroupByContainer = new NestedPropertyLastInChain() {Name = Product, NestedValue = new GroupByWrapper() {GroupByContainer = new AggregationPropertyContainer() {Name = UnitPrice, Value = Convert($it.Category.Product.UnitPrice), Next = new LastInChain() {Name = ProductName, Value = $it.Category.Product.ProductName, }, }, }, }, }, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void SingleDynamicGroupBy()
        {
            var filters = VerifyQueryDeserialization<DynamicProduct>(
                "groupby((ProductProperty))",
                ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = ProductProperty, Value = IIF($it.ProductProperties.ContainsKey(ProductProperty), $it.ProductPropertiesProductProperty, null), }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, })");
        }

        [Fact]
        public void GroupByOpenType_UnmodeledClrProperty_ResolvesFromDynamicContainer_NotClrMember()
        {
            // ExcludedClrProperty is a public CLR member excluded from the EDM model via [NotMapped].
            // On an open type, a groupby over that name must bind from the dynamic property container
            // (open-type semantics) rather than reflecting the excluded CLR member directly.
            IEdmModel model = GetModel<DynamicProductWithExcludedProperty>();
            ApplyClause clause = CreateApplyNode("groupby((ExcludedClrProperty))", model, typeof(DynamicProductWithExcludedProperty));

            var binder = new AggregationBinder(
                new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False },
                WebApiAssembliesResolverFactory.Create(),
                typeof(DynamicProductWithExcludedProperty),
                model,
                clause.Transformations.First());

            var query = Enumerable.Empty<DynamicProductWithExcludedProperty>().AsQueryable();
            var applyExpr = binder.Bind(query).Expression;
            var result = ExpressionStringBuilder.ToString(applyExpr);

            // Resolved from the dynamic container ...
            Assert.Contains("ProductProperties.ContainsKey(ExcludedClrProperty)", result);
            // ... and NOT bound to the excluded CLR member ($it.ExcludedClrProperty).
            Assert.DoesNotContain("$it.ExcludedClrProperty", result);
        }



        [Fact]
        public void SingleSum()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(SupplierID with sum as SupplierID)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = SupplierID, Value = Convert(Convert($it).Sum($it => $it.SupplierID)), }, })");
        }

        [Fact]
        public void SingleDynamicSum()
        {
            var filters = VerifyQueryDeserialization<DynamicProduct>(
                "aggregate(ProductProperty with sum as ProductProperty)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = ProductProperty, Value = Convert(Convert($it).Sum($it => IIF($it.ProductProperties.ContainsKey(ProductProperty), $it.ProductPropertiesProductProperty, null).SafeConvertToDecimal())), }, })");
        }

        [Fact]
        public void SingleMin()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(SupplierID with min as SupplierID)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = SupplierID, Value = Convert(Convert($it).Min($it => $it.SupplierID)), }, })");
        }

        [Fact]
        public void SingleDynamicMin()
        {
            var filters = VerifyQueryDeserialization<DynamicProduct>(
                "aggregate(ProductProperty with min as MinProductProperty)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = MinProductProperty, Value = Convert($it).Min($it => IIF($it.ProductProperties.ContainsKey(ProductProperty), $it.ProductPropertiesProductProperty, null)), }, })");
        }

        [Fact]
        public void SingleMax()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(SupplierID with max as SupplierID)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = SupplierID, Value = Convert(Convert($it).Max($it => $it.SupplierID)), }, })");
        }

        [Fact]
        public void SingleAverage()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(UnitPrice with average as AvgUnitPrice)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = AvgUnitPrice, Value = Convert(Convert($it).Average($it => $it.UnitPrice)), }, })");
        }

        [Fact]
        public void SingleCountDistinct()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(SupplierID with countdistinct as Count)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = Count, Value = Convert(Convert($it).Select($it => $it.SupplierID).Distinct().LongCount()), }, })");
        }

        [Fact]
        public void MultipleAggregate()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(SupplierID with sum as SupplierID, CategoryID with sum as CategoryID)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new AggregationPropertyContainer() {Name = CategoryID, Value = Convert(Convert($it).Sum($it => $it.CategoryID)), Next = new LastInChain() {Name = SupplierID, Value = Convert(Convert($it).Sum($it => $it.SupplierID)), }, }, })");
        }

        [Fact]
        public void GroupByAndAggregate()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((ProductName), aggregate(SupplierID with sum as SupplierID))",
                ".Select($it => new FlatteningWrapper`1() {Source = $it, GroupByContainer = new LastInChain() {Name = Property0, Value = Convert($it.SupplierID), }, })"
                + ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = ProductName, Value = $it.Source.ProductName, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, Container = new LastInChain() {Name = SupplierID, Value = Convert(Convert($it).Sum($it => Convert($it.GroupByContainer.Value))), }, })");
        }

        [Fact]
        public void GroupByAndMultipleAggregations()
        {
            var filters = VerifyQueryDeserialization(
                "groupby((ProductName), aggregate(SupplierID with sum as SupplierID, CategoryID with sum as CategoryID))",
                ".Select($it => new FlatteningWrapper`1() {Source = $it, GroupByContainer = new AggregationPropertyContainer() {Name = Property1, Value = Convert($it.SupplierID), Next = new LastInChain() {Name = Property0, Value = Convert($it.CategoryID), }, }, })"
                + ".GroupBy($it => new GroupByWrapper() {GroupByContainer = new LastInChain() {Name = ProductName, Value = $it.Source.ProductName, }, })"
                + ".Select($it => new AggregationWrapper() {GroupByContainer = $it.Key.GroupByContainer, Container = new AggregationPropertyContainer() {Name = CategoryID, Value = Convert(Convert($it).Sum($it => Convert($it.GroupByContainer.Next.Value))), Next = new LastInChain() {Name = SupplierID, Value = Convert(Convert($it).Sum($it => Convert($it.GroupByContainer.Value))), }, }, })");
        }

        [Theory]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        public void FlattenReferencedPropertiesUsesSharedCursorOnlyForWideInputs(int count)
        {
            string[] aggregates =
            {
                "SupplierID with sum as A0",
                "CategoryID with sum as A1",
                "UnitPrice with max as A2",
                "SupplierID with min as A3",
                "CategoryID with average as A4",
                "UnitPrice with min as A5",
                "SupplierID with max as A6",
                "CategoryID with min as A7",
                "UnitPrice with average as A8"
            };
            IEdmModel model = GetModel<Product>();
            ApplyClause clause = CreateApplyNode(
                "groupby((ProductName), aggregate(" + string.Join(",", aggregates.Take(count)) + "))",
                model,
                typeof(Product));
            var binder = new AggregationBinder(
                new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False },
                WebApiAssembliesResolverFactory.Create(),
                typeof(Product),
                model,
                clause.Transformations.First());

            binder.Bind(Enumerable.Empty<Product>().AsQueryable());

            FieldInfo field = typeof(AggregationBinder).GetField("_preFlattenedMap", BindingFlags.Instance | BindingFlags.NonPublic);
            var map = Assert.IsAssignableFrom<IDictionary<SingleValueNode, Expression>>(field.GetValue(binder));
            Assert.Equal(count, map.Count);
            var edges = new HashSet<Expression>();
            foreach (Expression mapped in map.Values)
            {
                Expression current = Assert.IsType<UnaryExpression>(mapped).Operand;
                current = Assert.IsAssignableFrom<MemberExpression>(current).Expression;
                while (current is MemberExpression edge && (edge.Member.Name == "Next" || edge.Member.Name == "Next1"))
                {
                    edges.Add(edge);
                    current = edge.Expression;
                }
            }

            if (count <= 7)
            {
                Assert.True(edges.Count > count - 1);
            }
            else
            {
                Assert.Equal(count - 1, edges.Count);
            }
        }

        [Fact]
        public void ClassicEFQueryShape()
        {
            var filters = VerifyQueryDeserialization(
                "aggregate(SupplierID with sum as SupplierID)",
                ".GroupBy($it => new NoGroupByWrapper())"
                + ".Select($it => new NoGroupByAggregationWrapper() {Container = new LastInChain() {Name = SupplierID, Value = $it.AsQueryable().Sum($it => $it.SupplierID), }, })",
                classicEF: true);
        }

        private Expression VerifyQueryDeserialization(string filter, string expectedResult = null, Action<ODataQuerySettings> settingsCustomizer = null, bool classicEF = false)
        {
            return VerifyQueryDeserialization<Product>(filter, expectedResult, settingsCustomizer, classicEF);
        }

        private Expression VerifyQueryDeserialization<T>(string clauseString, string expectedResult = null, Action<ODataQuerySettings> settingsCustomizer = null, bool classicEF = false) where T : class
        {
            IEdmModel model = GetModel<T>();
            ApplyClause clause = CreateApplyNode(clauseString, model, typeof(T));
            IWebApiAssembliesResolver assembliesResolver = WebApiAssembliesResolverFactory.Create();

            Func<ODataQuerySettings, ODataQuerySettings> customizeSettings = (settings) =>
            {
                if (settingsCustomizer != null)
                {
                    settingsCustomizer.Invoke(settings);
                }

                return settings;
            };

            var binder = classicEF
                ? new AggregationBinderEFFake(
                    customizeSettings(new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False }),
                    assembliesResolver,
                    typeof(T),
                    model,
                    clause.Transformations.First())
                : new AggregationBinder(
                    customizeSettings(new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False }),
                    assembliesResolver,
                    typeof(T),
                    model,
                    clause.Transformations.First());

            var query = Enumerable.Empty<T>().AsQueryable();

            var queryResult = binder.Bind(query);

            var applyExpr = queryResult.Expression;

            VerifyExpression<T>(applyExpr, expectedResult);

            return applyExpr;
        }

        private void VerifyExpression<T>(Expression clause, string expectedExpression)
        {
            // strip off the beginning part of the expression to get to the first
            // actual query operator
            string resultExpression = ExpressionStringBuilder.ToString(clause);
#if NETCOREAPP3_1
            var replace = "System.Linq.EmptyPartition`1[" + typeof(T).FullName + "]";
#else
            var replace = typeof(T).FullName + "[]";
#endif
            resultExpression = resultExpression.Replace(replace, string.Empty);
            Assert.True(resultExpression == expectedExpression,
                String.Format("Expected expression '{0}' but the deserializer produced '{1}'", expectedExpression, resultExpression));
        }

        private ApplyClause CreateApplyNode(string clause, IEdmModel model, Type entityType)
        {
            IEdmEntityType productType = model.SchemaElements.OfType<IEdmEntityType>().Single(t => t.Name == entityType.Name);
            Assert.NotNull(productType); // Guard

            IEdmEntitySet products = model.EntityContainer.FindEntitySet("Products");
            Assert.NotNull(products); // Guard

            ODataQueryOptionParser parser = new ODataQueryOptionParser(model, productType, products,
                new Dictionary<string, string> { { "$apply", clause } });

            return parser.ParseApply();
        }

        private IEdmModel GetModel<T>() where T : class
        {
            Type key = typeof(T);
            IEdmModel value;

            if (!_modelCache.TryGetValue(key, out value))
            {
                ODataModelBuilder model = ODataConventionModelBuilderFactory.Create();
                model.EntitySet<T>("Products");
                if (key == typeof(Product))
                {
                    model.EntityType<DerivedProduct>().DerivesFrom<Product>();
                    model.EntityType<DerivedCategory>().DerivesFrom<Category>();
                }

                value = _modelCache[key] = model.GetEdmModel();
            }
            return value;
        }

        private class AggregationBinderEFFake : AggregationBinder
        {
            internal AggregationBinderEFFake(ODataQuerySettings settings, IWebApiAssembliesResolver assembliesResolver, Type elementType, IEdmModel model, TransformationNode transformation) 
                : base(settings, assembliesResolver, elementType, model, transformation)
            {
            }

            internal override bool IsClassicEF(IQueryable query)
            {
                return true;
            }
        }
    }
}
