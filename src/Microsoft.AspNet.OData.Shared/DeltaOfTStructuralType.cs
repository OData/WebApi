//-----------------------------------------------------------------------------
// <copyright file="DeltaOfTStructuralType.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved. 
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Microsoft.AspNet.OData.Builder;
using Microsoft.AspNet.OData.Common;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.AspNet.OData.Formatter;
using Microsoft.OData.UriParser;

namespace Microsoft.AspNet.OData
{
    /// <summary>
    /// A class the tracks changes (i.e. the Delta) for a particular <typeparamref name="TStructuralType"/>.
    /// </summary>
    /// <typeparam name="TStructuralType">TStructuralType is the type of the instance this delta tracks changes for.</typeparam>
    [NonValidatingParameterBinding]
    public class Delta<TStructuralType> : TypedDelta, IDelta, IDeltaSetItem where TStructuralType : class
    {
        // cache property accessors for this type and all its derived types.
        private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyAccessor<TStructuralType>>> _propertyCache
            = new ConcurrentDictionary<Type, Dictionary<string, PropertyAccessor<TStructuralType>>>();

        private Dictionary<string, PropertyAccessor<TStructuralType>> _allProperties;
        private List<string> _updatableProperties;

        private HashSet<string> _changedProperties;

        // Nested resources or structures changed at this level.
        private Dictionary<string, object> _deltaNestedResources;

        private Dictionary<string, DynamicDeltaEntry> _deltaDynamicResources;

        private TStructuralType _instance;
        private Type _structuredType;

        private readonly PropertyInfo _dynamicDictionaryPropertyinfo;
        private PropertyInfo _instanceAnnotationsPropertyInfo;
        private HashSet<string> _changedDynamicProperties;
        private IDictionary<string, object> _dynamicDictionaryCache;

        /// <summary>
        /// Initializes a new instance of <see cref="Delta{TStructuralType}"/>.
        /// </summary>
        public Delta()
            : this(typeof(TStructuralType))
        {
        }

        /// <summary>
        /// Initializes a new instance of <see cref="Delta{TStructuralType}"/>.
        /// </summary>
        /// <param name="structuralType">The derived entity type or complex type for which the changes would be tracked.
        /// <paramref name="structuralType"/> should be assignable to instances of <typeparamref name="TStructuralType"/>.
        /// </param>
        public Delta(Type structuralType)
            : this(structuralType, updatableProperties: null)
        {
        }

        /// <summary>
        /// Initializes a new instance of <see cref="Delta{TStructuralType}"/>.
        /// </summary>
        /// <param name="structuralType">The derived entity type or complex type for which the changes will be tracked.
        /// <paramref name="structuralType"/> should be assignable to instances of <typeparamref name="TStructuralType"/>.
        /// </param>
        /// <param name="updatableProperties">The set of properties that can be updated or reset. Unknown property
        /// names, including those of dynamic properties, are ignored.</param>
        public Delta(Type structuralType, IEnumerable<string> updatableProperties)
            : this(structuralType, updatableProperties: updatableProperties, dynamicDictionaryPropertyInfo: null)
        {
        }

        /// <summary>
        /// Initializes a new instance of <see cref="Delta{TStructuralType}"/>.
        /// </summary>
        /// <param name="structuralType">The derived entity type or complex type for which the changes will be tracked.
        /// <paramref name="structuralType"/> should be assignable to instances of <typeparamref name="TStructuralType"/>.
        /// </param>
        /// <param name="updatableProperties">The set of properties that can be updated or reset. Unknown property
        /// names, including those of dynamic properties, are ignored.</param>
        /// <param name="dynamicDictionaryPropertyInfo">The property info that is used as a dictionary of dynamic
        /// properties. <c>null</c> means this entity type is not open.</param>                
        public Delta(Type structuralType, IEnumerable<string> updatableProperties, PropertyInfo dynamicDictionaryPropertyInfo)
            : this(structuralType, updatableProperties: updatableProperties, dynamicDictionaryPropertyInfo, isComplexType: false)
        {
        }

        /// <summary>
        /// Initializes a new instance of <see cref="Delta{TStructuralType}"/>.
        /// </summary>
        /// <param name="structuralType">The derived entity type or complex type for which the changes would be tracked.
        /// <paramref name="structuralType"/> should be assignable to instances of <typeparamref name="TStructuralType"/>.
        /// </param>
        /// <param name="updatableProperties">The set of properties that can be updated or reset. Unknown property
        /// names, including those of dynamic properties, are ignored.</param>
        /// <param name="dynamicDictionaryPropertyInfo">The property info that is used as a dictionary of dynamic
        /// properties. <c>null</c> means this entity type is not open.</param>
        /// <param name="isComplexType">Boolean value to determine if it's a complex type</param>
        public Delta(Type structuralType, IEnumerable<string> updatableProperties,
            PropertyInfo dynamicDictionaryPropertyInfo, bool isComplexType)
            : this(structuralType, updatableProperties: updatableProperties, dynamicDictionaryPropertyInfo, isComplexType, instanceAnnotationsPropertyInfo: null)
        {
        }

        /// <summary>
        /// Initializes a new instance of <see cref="Delta{TStructuralType}"/>.
        /// </summary>
        /// <param name="structuralType">The derived entity type or complex type for which the changes would be tracked.
        /// <paramref name="structuralType"/> should be assignable to instances of <typeparamref name="TStructuralType"/>.
        /// </param>
        /// <param name="updatableProperties">The set of properties that can be updated or reset. Unknown property
        /// names, including those of dynamic properties, are ignored.</param>
        /// <param name="dynamicDictionaryPropertyInfo">The property info that is used as a dictionary of dynamic
        /// properties. <c>null</c> means this entity type is not open.</param>
        /// <param name="isComplexType">Boolean value to determine if its a complex type</param>
        /// <param name="instanceAnnotationsPropertyInfo">The property info that is used as a container for instance annotations.</param>
        public Delta(Type structuralType, IEnumerable<string> updatableProperties,
            PropertyInfo dynamicDictionaryPropertyInfo, bool isComplexType, PropertyInfo instanceAnnotationsPropertyInfo)
        {
            _dynamicDictionaryPropertyinfo = dynamicDictionaryPropertyInfo;
            Reset(structuralType);
            InitializeProperties(updatableProperties);
            TransientInstanceAnnotationContainer = new ODataInstanceAnnotationContainer();
            _instanceAnnotationsPropertyInfo = instanceAnnotationsPropertyInfo;
            DeltaKind = EdmDeltaEntityKind.Entry;
            IsComplexType = isComplexType;
        }

        /// <inheritdoc/>
        public override Type StructuredType
            => _structuredType;

        /// <summary>
        /// Gets the nested resources changed at this level.
        /// </summary>
        internal IDictionary<string, object> DeltaNestedResources
        {
            get { return _deltaNestedResources; }
        }

        /// <inheritdoc/>
        public override Type ExpectedClrType { get; } = typeof(TStructuralType);

        /// <summary>
        /// The list of property names that can be updated.
        /// </summary>
        /// <remarks>When the list is modified, any modified properties that were removed from the list are no longer
        /// considered to be changed.</remarks>
        public IList<string> UpdatableProperties
            => _updatableProperties;

        /// <summary>
        /// Gets a value indicating whether the structured type is a complex type.
        /// </summary>
        public bool IsComplexType { get; private set; }

        /// <summary>
        /// Gets the enum type of <see cref="EdmDeltaEntityKind"/>.
        /// </summary>
        public EdmDeltaEntityKind DeltaKind { get; protected set; }

        /// <inheritdoc />
        public IODataInstanceAnnotationContainer TransientInstanceAnnotationContainer { get; set; }

        /// <inheritdoc />
        public ODataIdContainer ODataIdContainer { get; set; }

        /// <inheritdoc />
        public ODataPath ODataPath { get; set; }

        /// <inheritdoc />
        internal PropertyInfo InstanceAnnotationsPropertyInfo { get { return _instanceAnnotationsPropertyInfo; } }

        /// <inheritdoc/>
        public override void Clear()
        {
            Reset(_structuredType);
        }

        /// <inheritdoc/>
        public override bool TrySetPropertyValue(string name, object value)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw Error.ArgumentNull(nameof(name));
            }

            if (_instanceAnnotationsPropertyInfo?.Name == name)
            {
                IODataInstanceAnnotationContainer annotationValue = value as IODataInstanceAnnotationContainer;

                if (value != null && annotationValue == null)
                {
                    return false;
                }

                _instanceAnnotationsPropertyInfo.SetValue(_instance, annotationValue);

                return true;
            }

            IDelta delta = value as IDelta;
            if (_dynamicDictionaryPropertyinfo != null)
            {
                // Dynamic property can have the same name as the dynamic property dictionary.
                if (name == _dynamicDictionaryPropertyinfo.Name ||
                    !_allProperties.ContainsKey(name))
                {
                    if (_dynamicDictionaryCache == null)
                    {
                        _dynamicDictionaryCache =
                            GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, _instance, create: true);
                    }

                    _dynamicDictionaryCache[name] = value;
                    if (delta != null)
                    {
                        if (_deltaDynamicResources == null)
                        {
                            _deltaDynamicResources = new Dictionary<string, DynamicDeltaEntry>();
                        }

                        _deltaDynamicResources[name] = new DynamicDeltaEntry(delta, value);
                    }
                    else
                    {
                        _deltaDynamicResources?.Remove(name);
                    }

                    _changedDynamicProperties.Add(name);
                    return true;
                }
            }

            if (delta != null || value is IDeltaSet)
            {
                return TrySetNestedResourceInternal(name, value);
            }
            else
            {
                return TrySetPropertyValueInternal(name, value);
            }
        }

        /// <inheritdoc/>
        public override bool TryGetPropertyValue(string name, out object value)
        {
            if (name == null)
            {
                throw Error.ArgumentNull(nameof(name));
            }

            if (_instanceAnnotationsPropertyInfo?.Name == name)
            {
                value = _instanceAnnotationsPropertyInfo.GetValue(_instance);

                return value != null ? true : false;
            }

            if (_dynamicDictionaryPropertyinfo != null)
            {
                if (_dynamicDictionaryCache == null)
                {
                    _dynamicDictionaryCache =
                        GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, _instance, create: false);
                }

                if (_dynamicDictionaryCache != null && _dynamicDictionaryCache.TryGetValue(name, out value))
                {
                    return true;
                }
            }

            if (_deltaNestedResources.ContainsKey(name))
            {
                // If this is a nested resource, get the value from the dictionary of nested resources.
                object deltaNestedResource = _deltaNestedResources[name];

                Contract.Assert(deltaNestedResource != null, "deltaNestedResource != null");

                //If DeltaSet collection, we are handling delta collections so the value will be that itself and no need to get instance value
                if (deltaNestedResource is IDeltaSet)
                {
                    value = deltaNestedResource;

                    return true;
                }

                Contract.Assert(IsDeltaOfT(deltaNestedResource.GetType()));

                // Get the Delta<{NestedResourceType}>._instance using Reflection.
                FieldInfo field = deltaNestedResource.GetType().GetField("_instance", BindingFlags.NonPublic | BindingFlags.Instance);
                Debug.Assert(field != null, "field != null");
                value = field.GetValue(deltaNestedResource);
                return true;
            }
            else
            {
                // try to retrieve the value of property.
                PropertyAccessor<TStructuralType> cacheHit;
                if (_allProperties.TryGetValue(name, out cacheHit))
                {
                    value = cacheHit.GetValue(_instance);
                    return true;
                }
            }

            value = null;
            return false;
        }

        /// <summary>
        /// Attempts to get the value of the nested Property called <paramref name="name"/> from the underlying Entity.
        /// <remarks>
        /// Only properties that exist on Entity can be retrieved.
        /// Only modified nested properties can be retrieved.
        /// The nested Property type will be <see cref="IDelta"/> of its defined type.
        /// </remarks>
        /// </summary>
        /// <param name="name">The name of the nested property.</param>
        /// <param name="value">The value of the nested property.</param>
        /// <returns>true if the property was found and is a nested property; otherwise false</returns>
        [SuppressMessage("Microsoft.Design", "CA1007:UseGenericsWhereAppropriate")]
        public bool TryGetNestedPropertyValue(string name, out object value)
        {
            if (name == null)
            {
                throw Error.ArgumentNull(nameof(name));
            }

            if (!_deltaNestedResources.ContainsKey(name))
            {
                value = null;
                return false;
            }

            // This is a nested resource, the value returned must be an IDelta<T>
            // from the dictionary of nested resources to allow the traversal of
            // hierarchies of Delta<T>.
            object deltaNestedResource = _deltaNestedResources[name];

            Contract.Assert(deltaNestedResource != null, "deltaNestedResource != null");
            Contract.Assert(IsDeltaOfT(deltaNestedResource.GetType()));

            value = deltaNestedResource;
            return true;
        }

        /// <inheritdoc/>
        public override bool TryGetPropertyType(string name, out Type type)
        {
            if (name == null)
            {
                throw Error.ArgumentNull(nameof(name));
            }

            if (_dynamicDictionaryPropertyinfo != null)
            {
                if (_dynamicDictionaryCache == null)
                {
                    _dynamicDictionaryCache =
                        GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, _instance, create: false);
                }

                object dynamicValue;
                if (_dynamicDictionaryCache != null &&
                    _dynamicDictionaryCache.TryGetValue(name, out dynamicValue))
                {
                    if (dynamicValue == null)
                    {
                        type = null;
                        return false;
                    }

                    type = dynamicValue.GetType();
                    return true;
                }
            }

            PropertyAccessor<TStructuralType> value;
            if (_allProperties.TryGetValue(name, out value))
            {
                type = value.Property.PropertyType;
                return true;
            }

            type = null;
            return false;
        }

        /// <summary>
        /// Returns the instance that holds all the changes (and original values) being tracked by this Delta.
        /// </summary>
        [SuppressMessage("Microsoft.Design", "CA1024:UsePropertiesWhereAppropriate", Justification = "Not appropriate to be a property")]
        public TStructuralType GetInstance()
        {
            return _instance;
        }

        /// <summary>
        /// Returns the known properties that have been modified through this <see cref="Delta"/> as an
        /// <see cref="IEnumerable{T}" /> of property Names.
        /// Includes the structural properties at current level.
        /// Does not include the names of the changed dynamic properties.
        /// </summary>
        public override IEnumerable<string> GetChangedPropertyNames()
        {
            // Filter the changed structural properties and the changed nested resources by the updatable
            // properties in a single pass, so a name removed from UpdatableProperties is excluded whether
            // it is a structural property or a nested resource.
            return _changedProperties.Concat(_deltaNestedResources.Keys).Intersect(_updatableProperties);
        }

        /// <summary>
        /// Returns the known properties that have not been modified through this <see cref="Delta"/> as an
        /// <see cref="IEnumerable{T}" /> of property Names. Does not include the names of the changed dynamic
        /// properties.
        /// </summary>
        public override IEnumerable<string> GetUnchangedPropertyNames()
        {
            // UpdatableProperties could include arbitrary strings, filter by _allProperties
            return _updatableProperties.Intersect(_allProperties.Keys).Except(GetChangedPropertyNames());
        }

        /// <summary>
        /// Returns all known properties in this <see cref="Delta"/> as an
        /// <see cref="IEnumerable{T}" /> of property Names. Does not include the names of the changed dynamic
        /// properties.
        /// </summary>
        internal IEnumerable<string> GetAllPropertyNames()
        {
            // UpdatableProperties could include arbitrary strings, filter by _allProperties
            //return _updatableProperties.Intersect(_allProperties.Keys).Except(GetChangedPropertyNames());
            return GetChangedPropertyNames().Concat(GetUnchangedPropertyNames());
        }

        /// <summary>
        /// Copies the changed property values from the underlying entity (accessible via <see cref="GetInstance()" />)
        /// to the <paramref name="original"/> entity recursively.
        /// </summary>
        /// <param name="original">The entity to be updated.</param>
        public TStructuralType CopyChangedValues(TStructuralType original)
        {
            return CopyChangedValues(original, null, null);
        }

        [SuppressMessage("Microsoft.Maintainability", "CA1502:AvoidExcessiveComplexity")]
        [SuppressMessage("Microsoft.Performance", "CA1800:DoNotCastUnnecessarily")]
        internal TStructuralType CopyChangedValues(TStructuralType original, ODataAPIHandler<TStructuralType> apiHandler = null, ODataAPIHandlerFactory apiHandlerFactory = null)
        {
            bool? nestedInstancesClassified = null;
            HashSet<TypedDelta> nonReusableDeltas = null;
            return CopyChangedValues(original, apiHandler, apiHandlerFactory, this, ref nestedInstancesClassified, ref nonReusableDeltas);
        }

        private TStructuralType CopyChangedValues(TStructuralType original, ODataAPIHandler<TStructuralType> apiHandler,
            ODataAPIHandlerFactory apiHandlerFactory, TypedDelta classificationRoot, ref bool? nestedInstancesClassified, ref HashSet<TypedDelta> nonReusableDeltas)
        {
            if (original == null)
            {
                throw Error.ArgumentNull(nameof(original));
            }

            // Delta parameter type cannot be derived type of original
            // to prevent unrecognizable information from being applied to original resource.
            if (!_structuredType.IsAssignableFrom(original.GetType()))
            {
                throw Error.Argument(nameof(original), SRResources.DeltaTypeMismatch, _structuredType, original.GetType());
            }

            RuntimeHelpers.EnsureSufficientExecutionStack();

            // For regular non-structural properties at current level.
            PropertyAccessor<TStructuralType>[] propertiesToCopy =
                _changedProperties.Intersect(_updatableProperties).Select(s => _allProperties[s]).ToArray();
            foreach (PropertyAccessor<TStructuralType> propertyToCopy in propertiesToCopy)
            {
                propertyToCopy.Copy(_instance, original);
            }

            if (_dynamicDictionaryPropertyinfo != null)
            {
                CopyChangedDynamicValues(original, classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas);
            }

            CopyChangedNestedProperties(original, apiHandler, apiHandlerFactory, classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas);

            return original;
        }

        /// <summary>
        /// Copies the unchanged property values from the underlying entity (accessible via <see cref="GetInstance()"/>)
        /// to the <paramref name="original"/> entity.
        /// </summary>
        /// <param name="original">The entity to be updated.</param>
        public void CopyUnchangedValues(TStructuralType original)
        {
            if (original == null)
            {
                throw Error.ArgumentNull(nameof(original));
            }

            if (!_structuredType.IsInstanceOfType(original))
            {
                throw Error.Argument(nameof(original), SRResources.DeltaTypeMismatch, _structuredType, original.GetType());
            }

            IEnumerable<PropertyAccessor<TStructuralType>> propertiesToCopy = GetUnchangedPropertyNames().Select(s => _allProperties[s]);
            foreach (PropertyAccessor<TStructuralType> propertyToCopy in propertiesToCopy)
            {
                propertyToCopy.Copy(_instance, original);
            }

            CopyUnchangedDynamicValues(original);
        }

        /// <summary>
        /// Overwrites the <paramref name="original"/> entity with the changes tracked by this delta.
        /// </summary>
        /// <remarks>The semantics of this operation are equivalent to a HTTP PATCH operation, hence the name.</remarks>
        /// <param name="original">The entity to be updated.</param>
        public TStructuralType Patch(TStructuralType original)
        {
            if (IsComplexType)
            {
                original = ReassignComplexDerivedType(original, _structuredType, original.GetType(), ExpectedClrType) as TStructuralType;
            }

            return CopyChangedValues(original);
        }

        /// <summary>
        /// Overwrites the <paramref name="original"/> entity with the values stored in this delta.
        /// </summary>
        /// <param name="original">The entity to be updated.</param>
        /// <param name="apiHandler">API Handler for the entity.</param>
        public void Patch(TStructuralType original, IODataAPIHandler apiHandler)
        {
            Patch(original, apiHandler, null);
        }

        /// <summary>
        /// Overwrites the <paramref name="original"/> entity with the values stored in this delta.
        /// </summary>
        /// <param name="original">The entity to be updated.</param>
        /// <param name="apiHandler">API Handler for the entity.</param>
        /// <param name="apiHandlerFactory">API Handler Factory.</param>
        public void Patch(TStructuralType original, IODataAPIHandler apiHandler, ODataAPIHandlerFactory apiHandlerFactory)
        {
            Debug.Assert(apiHandler != null, "apiHandler != null");

            if (IsComplexType)
            {
                original = ReassignComplexDerivedType(original, _structuredType, original.GetType(), ExpectedClrType) as TStructuralType;
            }

            CopyChangedValues(original, apiHandler as ODataAPIHandler<TStructuralType>, apiHandlerFactory);            
        }

        /// <summary>
        /// Overwrites the <paramref name="original"/> entity with the values stored in this Delta.
        /// </summary>
        /// <param name="original">The entity to be updated.</param>
        /// <remarks>The semantics of this operation are equivalent to a HTTP PUT operation, hence the name.</remarks>
        public void Put(TStructuralType original)
        {
            CopyChangedValues(original);
            CopyUnchangedValues(original);
        }

        /// <summary>
        /// Update the instance object properties with the properties from the @odata.id object.
        /// </summary>
        /// <param name="original">The @odata.id object.</param>
        internal void UpdateUnchangedPropertiesInInstanceObject(TStructuralType original)
        {
            if (original == null)
            {
                throw Error.ArgumentNull(nameof(original));
            }

            if (!_structuredType.IsInstanceOfType(original))
            {
                throw Error.Argument(nameof(original), SRResources.DeltaTypeMismatch, _structuredType, original.GetType());
            }

            IEnumerable<PropertyAccessor<TStructuralType>> propertiesToCopy = GetUnchangedPropertyNames().Select(s => _allProperties[s]);
            foreach (PropertyAccessor<TStructuralType> propertyToCopy in propertiesToCopy)
            {
                propertyToCopy.Copy(original, _instance);
            }
        }

        /// <summary>
        /// Creates a new object of the derived type in a delta request.
        /// </summary>
        /// <param name="originalValue">The original value of the derived type</param>
        /// <param name="newType">The new <see cref="Type"/> of the object created from the derived type </param>
        /// <param name="originalType">The original <see cref="Type"/> of the derived type</param>
        /// <param name="declaredType">The declared <see cref="Type"/> of the derived type</param>
        /// <returns>A new object of the derived type</returns>
        private static dynamic ReassignComplexDerivedType(
            dynamic originalValue,
            Type newType,
            Type originalType,
            Type declaredType)
        {
            //As per OASIS discussion, changing a complex type from 1 derived type to another is allowed if both derived type have a common ancestor and the property
            //is declared in terms of a common ancestor. The logic below checks for a common ancestor. Create a new object of the derived type in delta request.
            //And copy the common properties.

            if (newType == originalType)
            {
                return originalValue;
            }

            Type newBaseType = newType;
            HashSet<Type> newBaseTypes = new HashSet<Type>();

            //Iterate till you find the declaring base type and add all that to hashset
            while (newBaseType != null && newBaseType != declaredType)
            {
                newBaseTypes.Add(newBaseType);
                newBaseType = newBaseType.BaseType;
            }

            newBaseTypes.Add(declaredType);

            //Here original type is the type for original (T) resource.
            //We will keep  going to base types and finally will get the Common Basetype for the derived complex types in to the originalType variable.

            //The new Original type, means the new complex type (T) which will replace the current complex type.
            dynamic newOriginalNestedResource = originalValue;

            while (originalType != null)
            {
                if (newBaseTypes.Contains(originalType))
                {
                    //Now originalType = common base type of the derived complex types.
                    //OriginalNested Resource = T(of current Complex type). We are creating newOriginalNestedResource (T - new complex type).
                    if (TypeHelper.HasDefaultConstructor(newType))
                    {
                        newOriginalNestedResource = Activator.CreateInstance(newType);
                    }
                    else
                    {
                        throw Error.InvalidOperation(SRResources.ElementClrTypeNull);
                    }

                    //Here we get all the properties of common base type and get value from original complex type(T) and 
                    //copy it to the new complex type newOriginalNestedResource(came as a part of Delta) 

                    foreach (PropertyInfo property in originalType.GetProperties())
                    {
                        object value = property.GetValue(originalValue);
                        property.SetValue(newOriginalNestedResource, value);
                    }

                    break;
                }

                originalType = originalType.BaseType;
            }

            return newOriginalNestedResource;
        }

        private static void CopyDynamicPropertyDictionary(IDictionary<string, object> source,
            IDictionary<string, object> dest, PropertyInfo dynamicPropertyInfo, TStructuralType targetEntity)
        {
            Contract.Assert(source != null);
            Contract.Assert(dynamicPropertyInfo != null);
            Contract.Assert(targetEntity != null);

            if (source.Count == 0)
            {
                if (dest != null)
                {
                    dest.Clear();
                }
            }
            else
            {
                if (dest == null)
                {
                    dest = GetDynamicPropertyDictionary(dynamicPropertyInfo, targetEntity, create: true);
                }
                else
                {
                    dest.Clear();
                }

                foreach (KeyValuePair<string, object> item in source)
                {
                    dest.Add(item);
                }
            }
        }

        private static IDictionary<string, object> GetDynamicPropertyDictionary(PropertyInfo propertyInfo,
            TStructuralType entity, bool create)
        {
            if (propertyInfo == null)
            {
                throw Error.ArgumentNull(nameof(propertyInfo));
            }

            if (entity == null)
            {
                throw Error.ArgumentNull(nameof(entity));
            }

            object propertyValue = propertyInfo.GetValue(entity);
            if (propertyValue != null)
            {
                return (IDictionary<string, object>)propertyValue;
            }

            if (create)
            {
                if (!propertyInfo.CanWrite)
                {
                    throw Error.InvalidOperation(SRResources.CannotSetDynamicPropertyDictionary, propertyInfo.Name,
                            entity.GetType().FullName);
                }
                IDictionary<string, object> newPropertyValue = new Dictionary<string, object>();

                propertyInfo.SetValue(entity, newPropertyValue);
                return newPropertyValue;
            }

            return null;
        }

        /// <summary>
        /// Attempts to get the property by the specified name.
        /// </summary>
        /// <param name="structural">The structural object.</param>
        /// <param name="propertyName">Name of the property.</param>
        /// <param name="propertyRef">Output for property value.</param>
        /// <returns>true if the property is found; false otherwise.</returns>
        private static bool TryGetPropertyRef(TStructuralType structural, string propertyName,
            out dynamic propertyRef)
        {
            propertyRef = null;
            PropertyInfo propertyInfo = structural.GetType().GetProperty(propertyName);
            if (propertyInfo != null)
            {
                propertyRef = propertyInfo.GetValue(structural, null);
                return true;
            }

            return false;
        }

        private void Reset(Type structuralType)
        {
            if (structuralType == null)
            {
                throw Error.ArgumentNull(nameof(structuralType));
            }

            if (!typeof(TStructuralType).IsAssignableFrom(structuralType))
            {
                throw Error.InvalidOperation(SRResources.DeltaEntityTypeNotAssignable, structuralType, typeof(TStructuralType));
            }

            _instance = Activator.CreateInstance(structuralType) as TStructuralType;
            _changedProperties = new HashSet<string>();
            _deltaNestedResources = new Dictionary<string, object>();
            _deltaDynamicResources = null;
            _structuredType = structuralType;

            _changedDynamicProperties = new HashSet<string>();
            _dynamicDictionaryCache = null;
        }

        private void InitializeProperties(IEnumerable<string> updatableProperties)
        {
            _allProperties = _propertyCache.GetOrAdd(
                _structuredType,
                (backingType) => backingType
                    .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => !IsIgnoredProperty(backingType.GetCustomAttributes(typeof(DataContractAttribute), inherit: true).Any(), p) && (p.GetSetMethod() != null || TypeHelper.IsCollection(p.PropertyType)) && p.GetGetMethod() != null)
                    .Select<PropertyInfo, PropertyAccessor<TStructuralType>>(p => new FastPropertyAccessor<TStructuralType>(p))
                    .ToDictionary(p => p.Property.Name));

            if (updatableProperties != null)
            {
                _updatableProperties = updatableProperties.Intersect(_allProperties.Keys).ToList();
            }
            else
            {
                _updatableProperties = new List<string>(_allProperties.Keys);
            }

            if (_dynamicDictionaryPropertyinfo != null)
            {
                _updatableProperties.Remove(_dynamicDictionaryPropertyinfo.Name);
            }
        }

        private static bool IsIgnoredProperty(bool isTypeDataContract, PropertyInfo propertyInfo)
        {
            //This is for Ignoring the property that matches below criteria
            //1. Its marked as NotMapped
            //2. Its a datacontract type but property is not marked as datamember
            //3. Its marked with IgnoreDataMember (but not where types datacontract and property marked with datamember)

            bool hasNotMappedAttr = propertyInfo.GetCustomAttributes(typeof(NotMappedAttribute), inherit: true).Any();

            if (hasNotMappedAttr)
            {
                return true;
            }

            if (isTypeDataContract)
            {
                return !propertyInfo.GetCustomAttributes(typeof(DataMemberAttribute), inherit: true).Any();
            }

            return propertyInfo.GetCustomAttributes(typeof(IgnoreDataMemberAttribute), inherit: true).Any();
        }

        // Copy changed dynamic properties and leave the unchanged dynamic properties
        private void CopyChangedDynamicValues(TStructuralType targetEntity, TypedDelta classificationRoot, ref bool? nestedInstancesClassified,
            ref HashSet<TypedDelta> nonReusableDeltas)
        {
            if (_dynamicDictionaryPropertyinfo == null)
            {
                return;
            }

            if (_dynamicDictionaryCache == null)
            {
                _dynamicDictionaryCache =
                    GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, _instance, create: false);
            }

            IDictionary<string, object> fromDictionary = _dynamicDictionaryCache;
            if (fromDictionary == null)
            {
                return;
            }

            IDictionary<string, object> toDictionary =
                GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, targetEntity, create: false);

            IDictionary<string, object> tempDictionary = toDictionary != null
                ? new Dictionary<string, object>(toDictionary)
                : new Dictionary<string, object>();

            foreach (string dynamicPropertyName in _changedDynamicProperties)
            {
                object materializedValue = fromDictionary[dynamicPropertyName];
                object dynamicPropertyValue = ResolveDynamicPropertyValue(dynamicPropertyName, materializedValue);
                if (nestedInstancesClassified == true && dynamicPropertyValue is TypedDelta retainedDelta &&
                    (nonReusableDeltas == null || !nonReusableDeltas.Contains(retainedDelta)) &&
                    retainedDelta.IsCurrentInstance(materializedValue))
                {
                    dynamicPropertyValue = materializedValue;
                }

                // a dynamic property value equal to null, it means to remove this dynamic property
                if (dynamicPropertyValue == null)
                {
                    tempDictionary.Remove(dynamicPropertyName);
                }
                else
                {
                    if (dynamicPropertyValue is IDelta)
                    {
                        TypedDelta typedDelta = dynamicPropertyValue as TypedDelta;
                        object instance;
                        if (typedDelta != null)
                        {
                            EnsureNestedInstancesClassified(classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas);
                        }

                        if (typedDelta != null &&
                            typedDelta.TryCopyChangedValues(null, classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas, out instance))
                        {
                            tempDictionary[dynamicPropertyName] = instance;
                        }
                        else
                        {
                            dynamic deltaObject = dynamicPropertyValue;
                            dynamic legacyInstance = deltaObject.GetInstance();
                            deltaObject.CopyChangedValues(legacyInstance);
                            tempDictionary[dynamicPropertyName] = legacyInstance;
                        }
                    }
                    else
                    {
                        tempDictionary[dynamicPropertyName] = dynamicPropertyValue;
                    }
                }
            }

            CopyDynamicPropertyDictionary(tempDictionary, toDictionary, _dynamicDictionaryPropertyinfo,
                targetEntity);

            if (ReferenceEquals(targetEntity, _instance) && _deltaDynamicResources != null)
            {
                foreach (string dynamicPropertyName in _changedDynamicProperties)
                {
                    DynamicDeltaEntry entry;
                    object materializedValue;
                    if (_deltaDynamicResources.TryGetValue(dynamicPropertyName, out entry) &&
                        fromDictionary.TryGetValue(dynamicPropertyName, out materializedValue))
                    {
                        entry.Source = materializedValue;
                        _deltaDynamicResources[dynamicPropertyName] = entry;
                    }
                }
            }
        }

        /// <summary>
        /// Copies changed nested properties and leaves the unchanged properties
        /// </summary>
        /// <param name="original">The structural object</param>
        /// <param name="apiHandler">API Handler for the entity.</param>
        /// <param name="apiHandlerFactory">API Handler Factory</param>
        /// <param name="classificationRoot">The root delta for this copy operation.</param>
        /// <param name="nestedInstancesClassified">Whether nested deltas have been classified for this operation.</param>
        /// <param name="nonReusableDeltas">The nested deltas that require new backing instances.</param>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Maintainability", "CA1502:AvoidExcessiveComplexity")]
        private void CopyChangedNestedProperties(TStructuralType original, ODataAPIHandler<TStructuralType> apiHandler,
            ODataAPIHandlerFactory apiHandlerFactory, TypedDelta classificationRoot, ref bool? nestedInstancesClassified, ref HashSet<TypedDelta> nonReusableDeltas)
        {
            // For nested resources.
            foreach (string nestedResourceName in _deltaNestedResources.Keys)
            {
                // Skip nested resources that are not in the updatable properties list,
                // consistent with how the structural properties above are handled.
                if (!_updatableProperties.Contains(nestedResourceName))
                {
                    continue;
                }

                // Patch for each nested resource changed under this TStructuralType.
                dynamic deltaNestedResource = _deltaNestedResources[nestedResourceName];
                dynamic originalNestedResource = null;

                if (deltaNestedResource is IDeltaSet)
                {
                    if (apiHandler != null)
                    {
                        IODataAPIHandler nestedApiHandler = apiHandler.GetNestedHandler(original, nestedResourceName);

                        if (nestedApiHandler != null)
                        {
                            deltaNestedResource.CopyChangedValues(nestedApiHandler, apiHandlerFactory);
                        }
                    }
                }
                else
                {
                    if (!TryGetPropertyRef(original, nestedResourceName, out originalNestedResource))
                    {
                        throw Error.Argument(nestedResourceName, SRResources.DeltaNestedResourceNameNotFound,
                            nestedResourceName, original.GetType());
                    }

                    TypedDelta typedDelta = deltaNestedResource as TypedDelta;
                    if (originalNestedResource == null)
                    {
                        object instance;
                        if (typedDelta != null)
                        {
                            EnsureNestedInstancesClassified(classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas);
                        }

                        if (typedDelta != null &&
                            typedDelta.TryCopyChangedValues(null, classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas, out instance))
                        {
                            _allProperties[nestedResourceName].SetValue(original, instance);
                        }
                        else
                        {
                            dynamic legacyInstance = deltaNestedResource.GetInstance();
                            deltaNestedResource.CopyChangedValues(legacyInstance);
                            _allProperties[nestedResourceName].SetValue(original, (object)legacyInstance);
                        }
                    }
                    else
                    {
                        // Recursively patch the subtree.
                        Contract.Assert(TypedDelta.IsDeltaOfT(((object)deltaNestedResource).GetType()), nestedResourceName + "'s corresponding value should be Delta<T> type but is not.");

                        Type newType = deltaNestedResource.StructuredType;
                        Type originalType = originalNestedResource.GetType();

                        if (deltaNestedResource.IsComplexType && newType != originalType)
                        {
                            originalNestedResource = ReassignComplexDerivedType(
                                originalNestedResource,
                                newType,
                                originalType,
                                deltaNestedResource.ExpectedClrType);

                            _structuredType.GetProperty(nestedResourceName).SetValue(original, (object)originalNestedResource);
                        }

                        object copiedNestedResource;
                        if (typedDelta == null ||
                            !typedDelta.TryCopyChangedValues((object)originalNestedResource, classificationRoot, ref nestedInstancesClassified,
                                ref nonReusableDeltas, out copiedNestedResource))
                        {
                            deltaNestedResource.CopyChangedValues(originalNestedResource);
                        }
                    }
                }

            }
        }

        // Classify once so null targets are fresh only where an excluded descendant
        // could otherwise retain a value through a shared backing instance.
        internal override bool CollectNonReusableDeltas(ref HashSet<TypedDelta> nonReusableDeltas)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            bool reusable = true;

            foreach (string propertyName in _changedProperties)
            {
                if (!_updatableProperties.Contains(propertyName))
                {
                    reusable = false;
                    break;
                }
            }

            foreach (KeyValuePair<string, object> nestedResource in _deltaNestedResources)
            {
                if (nestedResource.Value is IDeltaSet)
                {
                    continue;
                }

                if (!_updatableProperties.Contains(nestedResource.Key))
                {
                    reusable = false;
                    continue;
                }

                TypedDelta nestedDelta = nestedResource.Value as TypedDelta;
                if (nestedDelta != null &&
                    nestedDelta.CollectNonReusableDeltas(ref nonReusableDeltas) &&
                    nonReusableDeltas != null && nonReusableDeltas.Contains(nestedDelta))
                {
                    reusable = false;
                }
            }

            if (_dynamicDictionaryCache != null)
            {
                foreach (string dynamicPropertyName in _changedDynamicProperties)
                {
                    object currentValue = _dynamicDictionaryCache[dynamicPropertyName];
                    IDelta dynamicDelta = currentValue as IDelta ?? ResolveDynamicPropertyValue(dynamicPropertyName, currentValue) as IDelta;
                    TypedDelta nestedDelta = dynamicDelta as TypedDelta;
                    if (nestedDelta != null &&
                        nestedDelta.CollectNonReusableDeltas(ref nonReusableDeltas) &&
                        nonReusableDeltas != null && nonReusableDeltas.Contains(nestedDelta))
                    {
                        reusable = false;
                    }
                }
            }

            if (!reusable)
            {
                if (nonReusableDeltas == null)
                {
                    nonReusableDeltas = new HashSet<TypedDelta>(TypedDeltaReferenceComparer.Instance);
                }

                nonReusableDeltas.Add(this);
            }

            return true;
        }

        internal override bool IsCurrentInstance(object instance)
        {
            return GetType() == typeof(Delta<TStructuralType>) && ReferenceEquals(instance, _instance);
        }

        internal override bool TryCopyChangedValues(object original, TypedDelta classificationRoot, ref bool? nestedInstancesClassified,
            ref HashSet<TypedDelta> nonReusableDeltas, out object result)
        {
            TStructuralType target = original as TStructuralType;
            if (target == null)
            {
                if (original != null)
                {
                    result = null;
                    return false;
                }

                target = nonReusableDeltas == null || !nonReusableDeltas.Contains(this)
                    ? _instance
                    : Activator.CreateInstance(_structuredType) as TStructuralType;
                // Annotation containers are tracked separately from changed properties,
                // so copy the reference only when a filtered child needs a fresh target.
                if (_instanceAnnotationsPropertyInfo != null && _instanceAnnotationsPropertyInfo.CanWrite && !ReferenceEquals(target, _instance))
                {
                    _instanceAnnotationsPropertyInfo.SetValue(target, _instanceAnnotationsPropertyInfo.GetValue(_instance));
                }
            }

            if (GetType() == typeof(Delta<TStructuralType>))
            {
                result = CopyChangedValues(target, null, null, classificationRoot, ref nestedInstancesClassified, ref nonReusableDeltas);
            }
            else
            {
                dynamic runtimeDelta = this;
                runtimeDelta.CopyChangedValues(target);
                result = target;
            }

            return true;
        }

        private static void EnsureNestedInstancesClassified(TypedDelta classificationRoot, ref bool? nestedInstancesClassified,
            ref HashSet<TypedDelta> nonReusableDeltas)
        {
            if (nestedInstancesClassified == null)
            {
                classificationRoot.CollectNonReusableDeltas(ref nonReusableDeltas);
                nestedInstancesClassified = true;
            }
        }

        // After self-materialization, the current dictionary holds an object rather
        // than the original Delta. Preserve the correspondence by reference identity.
        private object ResolveDynamicPropertyValue(string name, object currentValue)
        {
            IDelta currentDelta = currentValue as IDelta;
            DynamicDeltaEntry entry;
            if (_deltaDynamicResources == null || !_deltaDynamicResources.TryGetValue(name, out entry))
            {
                if (currentDelta != null)
                {
                    if (_deltaDynamicResources == null)
                    {
                        _deltaDynamicResources = new Dictionary<string, DynamicDeltaEntry>();
                    }

                    _deltaDynamicResources[name] = new DynamicDeltaEntry(currentDelta, currentValue);
                }

                return currentValue;
            }

            if (ReferenceEquals(currentValue, entry.Delta) || ReferenceEquals(currentValue, entry.Source))
            {
                return entry.Delta;
            }

            if (currentDelta == null)
            {
                _deltaDynamicResources.Remove(name);
            }
            else
            {
                _deltaDynamicResources[name] = new DynamicDeltaEntry(currentDelta, currentValue);
            }

            return currentValue;
        }

        private struct DynamicDeltaEntry
        {
            internal DynamicDeltaEntry(IDelta delta, object source)
            {
                Delta = delta;
                Source = source;
            }

            internal IDelta Delta;
            internal object Source;
        }

        private sealed class TypedDeltaReferenceComparer : IEqualityComparer<TypedDelta>
        {
            internal static readonly TypedDeltaReferenceComparer Instance = new TypedDeltaReferenceComparer();

            public bool Equals(TypedDelta x, TypedDelta y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(TypedDelta obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }

        // Missing dynamic structural properties MUST be removed or set to null in *Put*
        private void CopyUnchangedDynamicValues(TStructuralType targetEntity)
        {
            if (_dynamicDictionaryPropertyinfo == null)
            {
                return;
            }

            if (_dynamicDictionaryCache == null)
            {
                _dynamicDictionaryCache =
                    GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, _instance, create: false);
            }

            IDictionary<string, object> toDictionary =
                    GetDynamicPropertyDictionary(_dynamicDictionaryPropertyinfo, targetEntity, create: false);

            if (_dynamicDictionaryCache == null)
            {
                if (toDictionary != null)
                {
                    toDictionary.Clear();
                }
            }
            else
            {
                IDictionary<string, object> tempDictionary = toDictionary != null
                    ? new Dictionary<string, object>(toDictionary)
                    : new Dictionary<string, object>();

                List<string> removedSet = tempDictionary.Keys.Except(_changedDynamicProperties).ToList();

                foreach (string name in removedSet)
                {
                    tempDictionary.Remove(name);
                }

                CopyDynamicPropertyDictionary(tempDictionary, toDictionary, _dynamicDictionaryPropertyinfo,
                    targetEntity);
            }
        }

        private bool TrySetPropertyValueInternal(string name, object value)
        {
            Debug.Assert(name != null);

            if (!(_allProperties.ContainsKey(name) && _updatableProperties.Contains(name)))
            {
                return false;
            }

            PropertyAccessor<TStructuralType> cacheHit = _allProperties[name];

            if (value == null && !EdmLibHelpers.IsNullable(cacheHit.Property.PropertyType))
            {
                return false;
            }

            Type propertyType = cacheHit.Property.PropertyType;
            if (value != null && !TypeHelper.IsCollection(propertyType) && !propertyType.IsAssignableFrom(value.GetType()))
            {
                return false;
            }

            cacheHit.SetValue(_instance, value);
            _changedProperties.Add(name);
            return true;
        }

        private bool TrySetNestedResourceInternal(string name, object deltaNestedResource)
        {
            Debug.Assert(name != null);

            if (!(_allProperties.ContainsKey(name) && _updatableProperties.Contains(name)))
            {
                return false;
            }

            if (_deltaNestedResources.ContainsKey(name))
            {
                // Ignore duplicated nested resource.
                return false;
            }

            //If EdmChangedObjectCollection, the instance value need not be set as we are handling delta collections,
            //as we consider the value as collection of Delta itself and not instance value of the field
            if (!(deltaNestedResource is IDeltaSet))
            {
                PropertyAccessor<TStructuralType> cacheHit = _allProperties[name];
                // Get the Delta<{NestedResourceType}>._instance using Reflection.
                FieldInfo field = deltaNestedResource.GetType().GetField("_instance", BindingFlags.NonPublic | BindingFlags.Instance);
                Debug.Assert(field != null, "field != null");
                cacheHit.SetValue(_instance, field.GetValue(deltaNestedResource));
            }

            // Add the nested resource in the hierarchy.
            // Note: We shouldn't add the structural properties to the <code>_changedProperties</code>, which
            // is used for keeping track of changed non-structural properties at current level.
            _deltaNestedResources[name] = deltaNestedResource;

            return true;
        }
    }
}
