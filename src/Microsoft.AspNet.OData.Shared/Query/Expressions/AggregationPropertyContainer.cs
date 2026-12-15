//-----------------------------------------------------------------------------
// <copyright file="AggregationPropertyContainer.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved. 
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq.Expressions;

namespace Microsoft.AspNet.OData.Query.Expressions
{
    /// <summary>
    /// Reperesent properties used in groupby and aggregate clauses to make them accessiable in further clauses/transformations
    /// </summary>
    /// <remarks>
    /// Properties form a balanced Next/Next1 tree. Root/Next/Next1 traversal preserves reverse input order.
    /// Separate scalar and nested node types distinguish zero, one and two children because EF requires
    /// the same initialized members whenever a CLR type appears more than once in a projection.
    /// </remarks>
    internal class AggregationPropertyContainer : PropertyContainer.NamedProperty<object>
    {
        public GroupByWrapper NestedValue
        {
            get
            {
                return (GroupByWrapper)this.Value;
            }
            set
            {
                Value = value;
            }
        }

        public AggregationPropertyContainer Next { get; set; }

        public AggregationPropertyContainer Next1 { get; set; }

        public override void ToDictionaryCore(Dictionary<string, object> dictionary, IPropertyMapper propertyMapper,
            bool includeAutoSelected)
        {
            base.ToDictionaryCore(dictionary, propertyMapper, includeAutoSelected);
            if (Next != null)
            {
                Next.ToDictionaryCore(dictionary, propertyMapper, includeAutoSelected);
            }

            if (Next1 != null)
            {
                Next1.ToDictionaryCore(dictionary, propertyMapper, includeAutoSelected);
            }
        }

        public override object GetValue()
        {
            // Value is object and when Value is populated form the DB by EF or other ORM, it will not auto converted to null as in case of real type
            if (Value == DBNull.Value)
            {
                return null;
            }

            return base.GetValue();
        }

        private class LastInChain : AggregationPropertyContainer
        {
        }

        private class NestedPropertyLastInChain : AggregationPropertyContainer
        {
        }

        private class NestedProperty : AggregationPropertyContainer
        {
        }

        private class PropertyWithBranches : AggregationPropertyContainer
        {
        }

        private class NestedPropertyWithBranches : AggregationPropertyContainer
        {
        }

        public static Expression CreateNextNamedPropertyContainer(IList<NamedPropertyExpression> properties)
        {
            return CreateNamedPropertyRange(properties, 0, properties.Count);
        }

        internal static Expression CreatePropertyAccess(Expression container, int index, int count)
        {
            Contract.Assert(index >= 0 && index < count);
            // Alias access must follow the same ranges used to construct the container.
            int start = 0;
            while (index != start + count - 1)
            {
                int nextCount = count / 2;
                int next1Count = count - nextCount - 1;
                if (index >= start + next1Count)
                {
                    container = Expression.Property(container, "Next");
                    start += next1Count;
                    count = nextCount;
                }
                else
                {
                    container = Expression.Property(container, "Next1");
                    count = next1Count;
                }
            }

            return container;
        }

        internal static IEnumerable<Expression> EnumeratePropertyAccesses(Expression container, int count)
        {
            Stack<KeyValuePair<Expression, int>> pending = null;
            while (count != 0)
            {
                yield return container;

                int nextCount = count / 2;
                int next1Count = count - nextCount - 1;
                if (next1Count != 0)
                {
                    if (pending == null)
                    {
                        pending = new Stack<KeyValuePair<Expression, int>>();
                    }

                    // Next owns the upper range; defer the lower Next1 range on the shared parent.
                    pending.Push(new KeyValuePair<Expression, int>(container, next1Count));
                }

                if (nextCount != 0)
                {
                    container = Expression.Property(container, "Next");
                    count = nextCount;
                    continue;
                }

                if (pending == null || pending.Count == 0)
                {
                    yield break;
                }

                KeyValuePair<Expression, int> branch = pending.Pop();
                container = Expression.Property(branch.Key, "Next1");
                count = branch.Value;
            }
        }

        private static Expression CreateNamedPropertyRange(IList<NamedPropertyExpression> properties, int start, int count)
        {
            if (count == 0)
            {
                return null;
            }

            // Root/Next/Next1 must still enumerate properties in reverse input order.
            int nextCount = count / 2;
            int next1Count = count - nextCount - 1;
            Expression next = CreateNamedPropertyRange(properties, start + next1Count, nextCount);
            Expression next1 = CreateNamedPropertyRange(properties, start, next1Count);
            return CreateNextNamedPropertyCreationExpression(properties[start + count - 1], next, next1);
        }

        private static Expression CreateNextNamedPropertyCreationExpression(NamedPropertyExpression property, Expression next, Expression next1)
        {
            Contract.Assert(property != null);
            Contract.Assert(property.Value != null);

            Type namedPropertyType = null;
            if (next1 != null)
            {
                namedPropertyType = property.Value.Type == typeof(GroupByWrapper) ? typeof(NestedPropertyWithBranches) : typeof(PropertyWithBranches);
            }
            else if (next != null)
            {
                if (property.Value.Type == typeof(GroupByWrapper))
                {
                    namedPropertyType = typeof(NestedProperty);
                }
                else
                {
                    namedPropertyType = typeof(AggregationPropertyContainer);
                }
            }
            else
            {
                if (property.Value.Type == typeof(GroupByWrapper))
                {
                    namedPropertyType = typeof(NestedPropertyLastInChain);
                }
                else
                {
                    namedPropertyType = typeof(LastInChain);
                }
            }

            List<MemberBinding> memberBindings = new List<MemberBinding>();

            memberBindings.Add(Expression.Bind(namedPropertyType.GetProperty("Name"), property.Name));

            if (property.Value.Type == typeof(GroupByWrapper))
            {
                memberBindings.Add(Expression.Bind(namedPropertyType.GetProperty("NestedValue"), property.Value));
            }
            else
            {
                memberBindings.Add(Expression.Bind(namedPropertyType.GetProperty("Value"), property.Value));
            }

            if (next != null)
            {
                memberBindings.Add(Expression.Bind(namedPropertyType.GetProperty("Next"), next));
            }

            if (next1 != null)
            {
                memberBindings.Add(Expression.Bind(namedPropertyType.GetProperty("Next1"), next1));
            }

            if (property.NullCheck != null)
            {
                memberBindings.Add(Expression.Bind(namedPropertyType.GetProperty("IsNull"), property.NullCheck));
            }

            return Expression.MemberInit(Expression.New(namedPropertyType), memberBindings);
        }
    }
}
