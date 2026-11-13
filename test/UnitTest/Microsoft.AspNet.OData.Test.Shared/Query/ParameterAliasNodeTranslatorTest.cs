//-----------------------------------------------------------------------------
// <copyright file="ParameterAliasNodeTranslatorTest.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved. 
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNet.OData.Query;
using Microsoft.AspNet.OData.Test.Abstraction;
using Microsoft.AspNet.OData.Test.Common;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.AspNet.OData.Test.Query
{
    public class ParameterAliasNodeTranslatorTest
    {
        private IEdmModel _model;
        private IEdmEntitySet _customersEntitySet;
        private IEdmEntityType _customerEntityType;
        private SingleValueNode _parameterAliasMappedNode;

        public ParameterAliasNodeTranslatorTest()
        {
            var builder = ODataConventionModelBuilderFactory.Create();
            builder.EntitySet<ParameterAliasCustomer>("Customers");
            builder.EntitySet<ParameterAliasOrder>("Orders");

            builder.EntityType<ParameterAliasCustomer>().Function("CollectionFunctionCall")
                .ReturnsCollection<int>().Parameter<int>("p1");

            builder.EntityType<ParameterAliasCustomer>().Function("EntityCollectionFunctionCall")
                .ReturnsCollectionFromEntitySet<ParameterAliasCustomer>("Customers").Parameter<int>("p1");

            builder.EntityType<ParameterAliasCustomer>().Function("SingleEntityFunctionCall")
                .Returns<ParameterAliasCustomer>().Parameter<int>("p1");

            builder.EntityType<ParameterAliasCustomer>().Function("SingleEntityFunctionCallWithoutParameters")
                .Returns<ParameterAliasCustomer>();

            builder.EntityType<ParameterAliasCustomer>().Function("SingleValueFunctionCall")
                .Returns<int>().Parameter<int>("p1");

            _model = builder.GetEdmModel();
            _customersEntitySet = _model.FindDeclaredEntitySet("Customers");
            _customerEntityType = _customersEntitySet.EntityType();
            _parameterAliasMappedNode = new ConstantNode(123);
        }

        [Fact]
        public void ParameterAliasExpansion_RejectsCyclesAndBranching()
        {
            var aliases = new Dictionary<string, SingleValueNode> { { "@cycle", new ParameterAliasNode("@cycle", null) } };
            var translator = new ParameterAliasNodeTranslator(aliases);

            Assert.Throws<ODataException>(() => new ParameterAliasNode("@cycle", null).Accept(translator));

            aliases = new Dictionary<string, SingleValueNode> { { "@p0", new ConstantNode(1) } };
            for (int i = 1; i <= 7; i++)
            {
                aliases.Add("@p" + i, new BinaryOperatorNode(BinaryOperatorKind.Add, new ParameterAliasNode("@p" + (i - 1), EdmCoreModel.Instance.GetInt32(false)), new ParameterAliasNode("@p" + (i - 1), EdmCoreModel.Instance.GetInt32(false))));
            }

            translator = new ParameterAliasNodeTranslator(aliases);
            Assert.Throws<ODataException>(() => new ParameterAliasNode("@p7", null).Accept(translator));
        }

        [Theory]
        [InlineData(100, false)]
        [InlineData(101, true)]
        public void ParameterAliasExpansion_EnforcesExactBoundary(int length, bool exceedsLimit)
        {
            var aliases = new Dictionary<string, SingleValueNode>();
            for (int i = 0; i < length - 1; i++)
            {
                aliases.Add("@p" + i, new ParameterAliasNode("@p" + (i + 1), null));
            }
            aliases.Add("@p" + (length - 1), new ConstantNode(123));
            var translator = new ParameterAliasNodeTranslator(aliases);
            var node = new ParameterAliasNode("@p0", null);

            if (exceedsLimit)
            {
                var exception = Assert.Throws<ODataException>(() => node.Accept(translator));
                Assert.Equal("The parameter alias expansion count exceeds the maximum allowed value of '100'.", exception.Message);
            }
            else
            {
                Assert.Equal(123, Assert.IsType<ConstantNode>(node.Accept(translator)).Value);
            }
        }

        [Fact]
        public void ParameterAliasExpansion_RejectsMutualCycle()
        {
            var aliases = new Dictionary<string, SingleValueNode> { { "@first", new ParameterAliasNode("@second", null) }, { "@second", new ParameterAliasNode("@first", null) } };
            var translator = new ParameterAliasNodeTranslator(aliases);

            ExceptionAssert.Throws<ODataException>(() => new ParameterAliasNode("@first", null).Accept(translator), "The parameter alias expansion count exceeds the maximum allowed value of '100'.");
        }

        [Theory]
        [InlineData("null")]
        [InlineData("clear")]
        [InlineData("remove")]
        public void ParameterAliasExpansion_UsesCurrentDictionaryWhenAliasIsUnavailable(string mutation)
        {
            var aliases = new Dictionary<string, SingleValueNode> { { "@p", mutation == "null" ? null : new ConstantNode(123) } };
            var translator = new ParameterAliasNodeTranslator(aliases);
            if (mutation == "clear")
            {
                aliases.Clear();
            }
            else if (mutation == "remove")
            {
                aliases.Remove("@p");
            }

            Assert.Null(Assert.IsType<ConstantNode>(new ParameterAliasNode("@p", null).Accept(translator)).Value);
        }

        [Fact]
        public void ParameterAliasExpansion_UsesCurrentValueAfterAliasIsReAdded()
        {
            var aliases = new Dictionary<string, SingleValueNode> { { "@p", new ConstantNode(123) } };
            var translator = new ParameterAliasNodeTranslator(aliases);
            aliases.Remove("@p");
            var updated = new ConstantNode(456);
            aliases.Add("@p", updated);

            Assert.Same(updated, new ParameterAliasNode("@p", null).Accept(translator));
        }

        [Fact]
        public void ParameterAliasExpansion_ResolvesMultipleAliases()
        {
            var first = new ConstantNode(123);
            var second = new ConstantNode(456);
            var translator = new ParameterAliasNodeTranslator(new Dictionary<string, SingleValueNode> { { "@first", first }, { "@second", second } });

            Assert.Same(first, new ParameterAliasNode("@first", null).Accept(translator));
            Assert.Same(second, new ParameterAliasNode("@second", null).Accept(translator));
        }

        [Fact]
        public void ParameterAliasExpansion_DoesNotCountNonAliasNodes()
        {
            var aliases = new Dictionary<string, SingleValueNode>();
            for (int i = 0; i < 99; i++)
            {
                aliases.Add("@p" + i, new ParameterAliasNode("@p" + (i + 1), null));
            }
            aliases.Add("@p99", new ConstantNode(123));
            var translator = new ParameterAliasNodeTranslator(aliases);
            for (int i = 0; i < 101; i++)
            {
                new ConstantNode(i).Accept(translator);
            }

            Assert.Equal(123, Assert.IsType<ConstantNode>(new ParameterAliasNode("@p0", null).Accept(translator)).Value);
        }

        [Fact]
        public void ParameterAliasExpansion_IsIsolatedBetweenTranslators()
        {
            var aliases = new Dictionary<string, SingleValueNode>();
            for (int i = 0; i < 99; i++)
            {
                aliases.Add("@p" + i, new ParameterAliasNode("@p" + (i + 1), null));
            }
            aliases.Add("@p99", new ConstantNode(123));
            var first = new ParameterAliasNodeTranslator(aliases);
            var second = new ParameterAliasNodeTranslator(new Dictionary<string, SingleValueNode>(aliases));

            Assert.Equal(123, Assert.IsType<ConstantNode>(new ParameterAliasNode("@p0", null).Accept(first)).Value);
            Assert.Equal(123, Assert.IsType<ConstantNode>(new ParameterAliasNode("@p0", null).Accept(second)).Value);
        }

        [Fact]
        public void Constructor_Throws_NullParameterAliasNodes()
        {
            // Arrange & Act & Assert
            ExceptionAssert.ThrowsArgumentNull(
                () => new ParameterAliasNodeTranslator(null),
                "parameterAliasNodes");
        }

        [Fact]
        public void ReturnsNull_ParameterAliasNotFound()
        {
            // Arrange
            var translator = new ParameterAliasNodeTranslator(new Dictionary<string, SingleValueNode>());
            var parameterAliasNode = new ParameterAliasNode("@unknown", null);

            // Act
            QueryNode translatedNode = parameterAliasNode.Accept(translator);

            // Assert
            var constantNode = Assert.IsType<ConstantNode>(translatedNode);
            Assert.Null(constantNode.Value);
        }

        [Fact]
        public void ReturnsNull_ParameterAliasMappedToNull()
        {
            var translator = new ParameterAliasNodeTranslator(
                new Dictionary<string, SingleValueNode> { { "@p", null } });
            var parameterAliasNode = new ParameterAliasNode("@p", null);

            QueryNode translatedNode = parameterAliasNode.Accept(translator);

            var constantNode = Assert.IsType<ConstantNode>(translatedNode);
            Assert.Null(constantNode.Value);
        }

        [Fact]
        public void CanTranslate_ParameterAliasChainAtExpansionLimit()
        {
            var parameterAliasNode = new ParameterAliasNode("@p0", null);
            IDictionary<string, SingleValueNode> parameterAliasNodes =
                CreateParameterAliasChain(ParameterAliasNodeTranslator.MaxParameterAliasExpansionCount);
            var translator = new ParameterAliasNodeTranslator(parameterAliasNodes);

            QueryNode translatedNode = parameterAliasNode.Accept(translator);

            var constantNode = Assert.IsType<ConstantNode>(translatedNode);
            Assert.Equal(123, constantNode.Value);
        }

        [Fact]
        public void ThrowsODataException_ParameterAliasChainBeyondExpansionLimit()
        {
            var parameterAliasNode = new ParameterAliasNode("@p0", null);
            IDictionary<string, SingleValueNode> parameterAliasNodes =
                CreateParameterAliasChain(ParameterAliasNodeTranslator.MaxParameterAliasExpansionCount + 1);
            var translator = new ParameterAliasNodeTranslator(parameterAliasNodes);

            ExceptionAssert.Throws<ODataException>(
                () => parameterAliasNode.Accept(translator),
                "The parameter alias expansion count exceeds the maximum allowed value of '100'.");
        }

        [Fact]
        public void ThrowsODataException_CyclicParameterAliases()
        {
            var parameterAliasNodes = new Dictionary<string, SingleValueNode>
            {
                { "@first", new ParameterAliasNode("@second", null) },
                { "@second", new ParameterAliasNode("@first", null) }
            };
            var translator = new ParameterAliasNodeTranslator(parameterAliasNodes);
            var parameterAliasNode = new ParameterAliasNode("@first", null);

            ExceptionAssert.Throws<ODataException>(
                () => parameterAliasNode.Accept(translator),
                "The parameter alias expansion count exceeds the maximum allowed value of '100'.");
        }

        [Fact]
        public void CanTranslate_ParameterAliasNode()
        {
            // Arrange
            var translator = new ParameterAliasNodeTranslator(
                new Dictionary<string, SingleValueNode> { { "@p", _parameterAliasMappedNode } });
            var parameterAliasNode = new ParameterAliasNode("@p", null);

            // Act
            QueryNode translatedNode = parameterAliasNode.Accept(translator);

            // Assert
            Assert.Same(_parameterAliasMappedNode, translatedNode);
        }

        [Fact]
        public void CanTranslate_AllNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Orders/all(order: order/ID eq @p)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(allNode.Body);
            var convertNode = Assert.IsType<ConvertNode>(binaryOperatorNode.Right);
            Assert.Same(_parameterAliasMappedNode, convertNode.Source);
        }

        [Fact]
        public void CanTranslate_AnyNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Orders/any(order: @p ne order/ID)");

            // Assert
            var anyNode = Assert.IsType<AnyNode>(translatedNode);
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(anyNode.Body);
            var convertNode = Assert.IsType<ConvertNode>(binaryOperatorNode.Left);
            Assert.Same(_parameterAliasMappedNode, convertNode.Source);
        }

        [Fact]
        public void CanTranslate_CollectionFunctionCallNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Default.CollectionFunctionCall(p1=@p)/all(r : r ne null)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var collectionFunctionCallNode = Assert.IsType<CollectionFunctionCallNode>(allNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(collectionFunctionCallNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
            namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(collectionFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_CollectionNavigationNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Orders/all(order : order ne null)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var collectionNavigationNode = Assert.IsType<CollectionNavigationNode>(allNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(collectionNavigationNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_CollectionOpenPropertyAccessNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/OpenComplex/CollectionProperty/all(p : p ne null)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var collectionOpenPropertyAccessNode = Assert.IsType<CollectionOpenPropertyAccessNode>(allNode.Source);
            var singleComplexNode = Assert.IsType<SingleComplexNode>(collectionOpenPropertyAccessNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleComplexNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_CollectionPropertyAccessNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Addresses/all(a : a ne null)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var collectionComplexNode = Assert.IsType<CollectionComplexNode>(allNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(collectionComplexNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_CollectionResourceCastNode_FroComplex()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Addresses/Microsoft.AspNet.OData.Test.Query.ParameterAliasAddress/all(a : a ne null)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var collectionPropertyCastNode = Assert.IsType<CollectionResourceCastNode>(allNode.Source);
            var collectionComplexNode = Assert.IsType<CollectionComplexNode>(collectionPropertyCastNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(collectionComplexNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_CollectionResourceCastNode_ForEntity()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Orders/Microsoft.AspNet.OData.Test.Query.ParameterAliasOrder/all(o : o ne null)");

            // Assert
            var allNode = Assert.IsType<AllNode>(translatedNode);
            var entityCollectionCastNode = Assert.IsType<CollectionResourceCastNode>(allNode.Source);
            var collectionNavigationNode = Assert.IsType<CollectionNavigationNode>(entityCollectionCastNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(collectionNavigationNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_CollectionResourceFunctionCallNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Default.EntityCollectionFunctionCall(p1=@p)/any(r : r eq null)");

            // Assert
            var anyNode = Assert.IsType<AnyNode>(translatedNode);
            var entityCollectionFunctionCallNode = Assert.IsType<CollectionResourceFunctionCallNode>(anyNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(entityCollectionFunctionCallNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
            namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(entityCollectionFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleResourceCastNode_ForEntity()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Microsoft.AspNet.OData.Test.Query.ParameterAliasCustomer eq null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleEntityCastNode = Assert.IsType<SingleResourceCastNode>(binaryOperatorNode.Left);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleEntityCastNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleResourceFunctionCallNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Default.SingleEntityFunctionCall(p1=@p) eq null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(binaryOperatorNode.Left);
            var singleEntityFunctionCallSourceNode = Assert.IsType<SingleResourceFunctionCallNode>(singleEntityFunctionCallNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallSourceNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
            namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleResourceFunctionCallNodeWithoutParameters()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/Default.SingleEntityFunctionCallWithoutParameters() eq null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(binaryOperatorNode.Left);
            var singleEntityFunctionCallSourceNode = Assert.IsType<SingleResourceFunctionCallNode>(singleEntityFunctionCallNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallSourceNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
            Assert.Empty(singleEntityFunctionCallNode.Parameters);
        }

        [Fact]
        public void CanTranslate_SingleNavigationNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/SpecialOrder eq null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleNavigationNode = Assert.IsType<SingleNavigationNode>(binaryOperatorNode.Left);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleNavigationNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleResourceCastNode_ForComplex()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/SpecialAddress/Microsoft.AspNet.OData.Test.Query.ParameterAliasAddress eq null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleValueCastNode = Assert.IsType<SingleResourceCastNode>(binaryOperatorNode.Left);
            var singleComplexNode = Assert.IsType<SingleComplexNode>(singleValueCastNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleComplexNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleValueFunctionCallNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("null ne Default.SingleEntityFunctionCall(p1=@p)/Default.SingleValueFunctionCall(p1=@p)");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var convertNode = Assert.IsType<ConvertNode>(binaryOperatorNode.Right);
            var singleValueFunctionCallNode = Assert.IsType<SingleValueFunctionCallNode>(convertNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleValueFunctionCallNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
            namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleValueFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleValueOpenPropertyAccessNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/OpenComplex/Unknown ne null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleValueOpenPropertyAccessNode = Assert.IsType<SingleValueOpenPropertyAccessNode>(binaryOperatorNode.Left);
            var singleComplexNode = Assert.IsType<SingleComplexNode>(singleValueOpenPropertyAccessNode.Source);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleComplexNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_SingleValuePropertyAccessNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("Default.SingleEntityFunctionCall(p1=@p)/SpecialAddress ne null");

            // Assert
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(translatedNode);
            var singleComplexNode = Assert.IsType<SingleComplexNode>(binaryOperatorNode.Left);
            var singleEntityFunctionCallNode = Assert.IsType<SingleResourceFunctionCallNode>(singleComplexNode.Source);
            var namedFunctionParameterNode = Assert.IsType<NamedFunctionParameterNode>(singleEntityFunctionCallNode.Parameters.Single());
            Assert.Same(_parameterAliasMappedNode, namedFunctionParameterNode.Value);
        }

        [Fact]
        public void CanTranslate_UnaryOperatorNode()
        {
            // Arrange & Act
            QueryNode translatedNode = TranslateFilterExpression("not(@p eq 123)");

            // Assert
            var unaryOperatorNode = Assert.IsType<UnaryOperatorNode>(translatedNode);
            var binaryOperatorNode = Assert.IsType<BinaryOperatorNode>(unaryOperatorNode.Operand);
            var convertNode = Assert.IsType<ConvertNode>(binaryOperatorNode.Left);
            Assert.Same(_parameterAliasMappedNode, convertNode.Source);
        }

        private QueryNode TranslateFilterExpression(string filter)
        {
            var parser = new ODataQueryOptionParser(_model, _customerEntityType, _customersEntitySet,
                new Dictionary<string, string> { { "$filter", filter } });
            FilterClause filterClause = parser.ParseFilter();
            var translator = new ParameterAliasNodeTranslator(
                new Dictionary<string, SingleValueNode> { { "@p", _parameterAliasMappedNode } });
            QueryNode translatedNode = filterClause.Expression.Accept(translator);
            return translatedNode;
        }

        private static IDictionary<string, SingleValueNode> CreateParameterAliasChain(int expansionCount)
        {
            var parameterAliasNodes = new Dictionary<string, SingleValueNode>();

            for (int i = 0; i < expansionCount - 1; i++)
            {
                parameterAliasNodes.Add("@p" + i, new ParameterAliasNode("@p" + (i + 1), null));
            }

            parameterAliasNodes.Add("@p" + (expansionCount - 1), new ConstantNode(123));
            return parameterAliasNodes;
        }

        private class ParameterAliasCustomer
        {
            public int ID { get; set; }
            public ParameterAliasOpenComplexType OpenComplex { get; set; }
            public ParameterAliasOrder SpecialOrder { get; set; }
            public ParameterAliasAddress SpecialAddress { get; set; }
            public IList<ParameterAliasAddress> Addresses { get; set; }
            public IList<ParameterAliasOrder> Orders { get; set; }
        }

        private class ParameterAliasOpenComplexType
        {
            public IDictionary<string, object> DynamicProperties { get; set; }
        }

        private class ParameterAliasOrder
        {
            public int ID { get; set; }
        }

        private class ParameterAliasAddress
        {
            public string Street { get; set; }
        }
    }
}
