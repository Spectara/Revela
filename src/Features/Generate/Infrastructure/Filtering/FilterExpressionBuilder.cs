using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

using Spectara.Revela.Features.Generate.Filtering.Ast;
using Spectara.Revela.Sdk.Models;
using Spectara.Revela.Sdk.Models.Manifest;

namespace Spectara.Revela.Features.Generate.Filtering;

/// <summary>
/// Builds LINQ expressions from filter AST nodes.
/// </summary>
/// <remarks>
/// Supports filtering <see cref="ImageContent"/> with properties:
/// <list type="bullet">
/// <item><c>filename</c> - Image filename</item>
/// <item><c>width</c>, <c>height</c> - Dimensions</item>
/// <item><c>dateTaken</c> - Date the photo was taken</item>
/// <item><c>rating</c>, <c>title</c>, <c>description</c>, <c>keywords</c> - XMP metadata</item>
/// <item><c>exif.*</c> - EXIF properties (make, model, iso, fNumber, etc.)</item>
/// <item><c>exif.raw.*</c> - Raw EXIF dictionary values</item>
/// </list>
/// <para>
/// <c>contains(keywords, 'x')</c> tests list properties for a whole entry (case-insensitive);
/// on strings, <c>contains</c> is a substring test.
/// </para>
/// </remarks>
internal sealed class FilterExpressionBuilder
{
    private readonly ParameterExpression parameter;
    private readonly string source;

    /// <summary>
    /// Supported functions and their implementations.
    /// </summary>
    private static readonly FrozenDictionary<string, Func<FilterExpressionBuilder, CallNode, Expression>> Functions = new Dictionary<string, Func<FilterExpressionBuilder, CallNode, Expression>>(StringComparer.OrdinalIgnoreCase)
    {
        ["year"] = (b, n) => b.BuildDatePartFunction(n, "Year"),
        ["month"] = (b, n) => b.BuildDatePartFunction(n, "Month"),
        ["day"] = (b, n) => b.BuildDatePartFunction(n, "Day"),
        ["contains"] = (b, n) => b.BuildStringFunction(n, "Contains"),
        ["starts_with"] = (b, n) => b.BuildStringFunction(n, "StartsWith"),
        ["ends_with"] = (b, n) => b.BuildStringFunction(n, "EndsWith"),
        ["lower"] = (b, n) => b.BuildToLowerFunction(n),
        ["upper"] = (b, n) => b.BuildToUpperFunction(n)
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Statically cached reflection for the exif.raw.* dictionary access path.
    // Looked up once via the typed `nameof` expression \u2014 the AOT/trim analyzer
    // can prove the targets are reachable and preserve them.
    private static readonly PropertyInfo ExifProperty = typeof(ImageContent).GetProperty(nameof(ImageContent.Exif))!;
    private static readonly PropertyInfo RawProperty = typeof(ExifData).GetProperty(nameof(ExifData.Raw))!;
    private static readonly MethodInfo RawContainsKeyMethod = typeof(IReadOnlyDictionary<string, string>).GetMethod(nameof(IReadOnlyDictionary<,>.ContainsKey))!;
    private static readonly MethodInfo RawGetItemMethod = typeof(IReadOnlyDictionary<string, string>).GetMethod("get_Item")!;
    private static readonly MethodInfo ListContainsMethod = ((Func<IReadOnlyList<string>?, string?, bool>)ListContainsIgnoreCase).Method;

    /// <summary>
    /// Initializes a new instance of the <see cref="FilterExpressionBuilder"/> class.
    /// </summary>
    /// <param name="source">The original filter string for error messages.</param>
    public FilterExpressionBuilder(string source)
    {
        this.source = source;
        parameter = Expression.Parameter(typeof(ImageContent), "img");
    }

    /// <summary>
    /// Builds a filter expression from the AST.
    /// </summary>
    /// <param name="ast">The root AST node.</param>
    /// <returns>A compiled predicate for filtering images.</returns>
    public Expression<Func<ImageContent, bool>> Build(FilterNode ast)
    {
        var body = BuildNode(ast);

        // Ensure result is boolean
        if (body.Type != typeof(bool))
        {
            throw CreateError("Filter expression must evaluate to a boolean", ast.Position);
        }

        return Expression.Lambda<Func<ImageContent, bool>>(body, parameter);
    }

    private Expression BuildNode(FilterNode node) => node switch
    {
        BinaryNode binary => BuildBinary(binary),
        UnaryNode unary => BuildUnary(unary),
        CallNode call => BuildCall(call),
        PropertyNode property => BuildPropertyAccess(property.Path, property.Position),
        ConstantNode constant => Expression.Constant(constant.Value, constant.Value?.GetType() ?? typeof(object)),
        null => throw new ArgumentNullException(nameof(node))
    };

    private Expression BuildBinary(BinaryNode node)
    {
        var left = BuildNode(node.Left);
        var right = BuildNode(node.Right);

        // Handle logical operators
        if (node.Operator is BinaryOperator.And or BinaryOperator.Or)
        {
            // Ensure both sides are boolean
            if (left.Type != typeof(bool))
            {
                throw CreateError("Left side of logical operator must be boolean", node.Left.Position);
            }

            if (right.Type != typeof(bool))
            {
                throw CreateError("Right side of logical operator must be boolean", node.Right.Position);
            }

            return node.Operator == BinaryOperator.And
                ? Expression.AndAlso(left, right)
                : Expression.OrElse(left, right);
        }

        // Handle comparison operators - need to unify types
        (left, right) = UnifyTypes(left, right, node);

        return node.Operator switch
        {
            BinaryOperator.Equal => BuildNullSafeEqual(left, right),
            BinaryOperator.NotEqual => Expression.Not(BuildNullSafeEqual(left, right)),
            BinaryOperator.LessThan => BuildNullSafeComparison(left, right, Expression.LessThan),
            BinaryOperator.LessThanOrEqual => BuildNullSafeComparison(left, right, Expression.LessThanOrEqual),
            BinaryOperator.GreaterThan => BuildNullSafeComparison(left, right, Expression.GreaterThan),
            BinaryOperator.GreaterThanOrEqual => BuildNullSafeComparison(left, right, Expression.GreaterThanOrEqual),
            BinaryOperator.And => Expression.AndAlso(left, right),
            BinaryOperator.Or => Expression.OrElse(left, right),
            _ => throw new InvalidOperationException($"Unhandled operator: {node.Operator}")
        };
    }

    private Expression BuildUnary(UnaryNode node)
    {
        var operand = BuildNode(node.Operand);

        if (operand.Type != typeof(bool))
        {
            throw CreateError("'not' operator requires a boolean operand", node.Operand.Position);
        }

        return Expression.Not(operand);
    }

    private Expression BuildCall(CallNode node)
    {
        if (!Functions.TryGetValue(node.FunctionName, out var builder))
        {
            throw CreateError($"Unknown function '{node.FunctionName}'", node.Position);
        }

        return builder(this, node);
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:Members attributed with RequiresUnreferencedCode may break when trimming",
        Justification = "Expression.Property uses only PropertyInfo overloads (no string-based lookup). LookupProperty navigates ImageContent/ExifData via class-level [DynamicallyAccessedMembers(PublicProperties)].")]
    private Expression BuildPropertyAccess(IReadOnlyList<string> path, int position)
    {
        Expression current = parameter;
        var currentType = typeof(ImageContent);
        var nullChecks = new List<Expression>();

        for (var i = 0; i < path.Count; i++)
        {
            var segment = path[i];

            // Special case: exif.raw.* dictionary access
            if (i >= 1 && path[i - 1].Equals("raw", StringComparison.OrdinalIgnoreCase) &&
                path.Count > 1 && path[i - 2].Equals("exif", StringComparison.OrdinalIgnoreCase))
            {
                // Build dictionary access: exif.Raw["key"]
                // Use cached PropertyInfo/MethodInfo (no string-based reflection
                // — Expression.Property(_, string) is annotated RequiresUnreferencedCode
                // and breaks under PublishAot for non-DAM-annotated targets).
                var dictKey = segment;
                var exifProp = Expression.Property(parameter, ExifProperty);
                var rawProp = Expression.Property(exifProp, RawProperty);
                var keyConst = Expression.Constant(dictKey);

                var containsCall = Expression.Call(rawProp, RawContainsKeyMethod, keyConst);
                var getValue = Expression.Call(rawProp, RawGetItemMethod, keyConst);

                // Null-safe access
                return Expression.Condition(
                    Expression.AndAlso(
                        Expression.AndAlso(
                            Expression.NotEqual(exifProp, Expression.Constant(null, typeof(ExifData))),
                            Expression.NotEqual(rawProp, Expression.Constant(null, typeof(IReadOnlyDictionary<string, string>)))
                        ),
                        containsCall
                    ),
                    getValue,
                    Expression.Constant(null, typeof(string))
                );
            }

            // Find property (case-insensitive)
            var property = LookupProperty(currentType, segment)
                ?? throw CreateError($"Unknown property '{string.Join(".", path.Take(i + 1))}'", position);

            current = Expression.Property(current, property);
            currentType = property.PropertyType;

            // Track null checks for reference types and nullable value types in the path
            // (but not for the final property - we want to return null/default if parent is null)
            if (i < path.Count - 1 && !currentType.IsValueType)
            {
                nullChecks.Add(Expression.NotEqual(current, Expression.Constant(null, currentType)));
            }
        }

        // If we have null checks (e.g., exif.make), wrap in a conditional
        if (nullChecks.Count > 0)
        {
            // Combine all null checks with AndAlso
            var combinedCheck = nullChecks.Aggregate(Expression.AndAlso);

            // Determine the default value based on the property type
            var defaultValue = GetDefaultValueExpression(currentType);

            return Expression.Condition(combinedCheck, current, defaultValue);
        }

        return current;
    }

    /// <summary>
    /// Looks up a public instance property on <paramref name="type"/> by name (case-insensitive).
    /// </summary>
    /// <remarks>
    /// Trim-safe: <paramref name="type"/> walks the chain starting at
    /// <see cref="ImageContent"/>, then <see cref="ExifData"/>, then primitive
    /// leaves. Both root types carry a class-level
    /// <see cref="DynamicallyAccessedMembersAttribute"/> annotation that
    /// preserves their public properties at trim time. The analyzer cannot see
    /// this through <see cref="PropertyInfo.PropertyType"/>, so the warning is
    /// suppressed here at minimum scope.
    /// </remarks>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2070:'this' argument does not satisfy 'DynamicallyAccessedMembersAttribute' in call to target method. The parameter of method does not have matching annotations.",
        Justification = "ImageContent and ExifData carry class-level [DynamicallyAccessedMembers(PublicProperties)]; navigation only walks these types and primitive leaves.")]
    private static PropertyInfo? LookupProperty(Type type, string segment)
        => type.GetProperty(
            segment,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

    /// <summary>
    /// Gets a default value expression for the given type.
    /// </summary>
    private static Expression GetDefaultValueExpression(Type type)
    {
        // For nullable types, return null
        if (!type.IsValueType || Nullable.GetUnderlyingType(type) != null)
        {
            return Expression.Constant(null, type);
        }

        // For value types, return default
        return Expression.Default(type);
    }

    private Expression BuildDatePartFunction(CallNode node, string partName)
    {
        if (node.Arguments.Count != 1)
        {
            throw CreateError($"'{node.FunctionName}' function requires exactly 1 argument", node.Position);
        }

        var dateExpr = BuildNode(node.Arguments[0]);

        // Handle DateTime? by unwrapping the underlying value
        if (dateExpr.Type == typeof(DateTime?))
        {
            // nullable.HasValue ≡ (nullable != null)  — AOT-safe (no string lookup).
            var hasValue = Expression.NotEqual(dateExpr, Expression.Constant(null, typeof(DateTime?)));
            // nullable.Value ≡ (T)nullable           — AOT-safe (no string lookup).
            var value = Expression.Convert(dateExpr, typeof(DateTime));
            var partProperty = typeof(DateTime).GetProperty(partName)!;
            var part = Expression.Property(value, partProperty);

            // Return null if date is null, otherwise return the part
            return Expression.Condition(
                hasValue,
                Expression.Convert(part, typeof(int?)),
                Expression.Constant(null, typeof(int?))
            );
        }

        if (dateExpr.Type == typeof(DateTime))
        {
            var partProperty = typeof(DateTime).GetProperty(partName)!;
            return Expression.Property(dateExpr, partProperty);
        }

        throw CreateError($"'{node.FunctionName}' function requires a date argument", node.Position);
    }

    private Expression BuildStringFunction(CallNode node, string methodName)
    {
        if (node.Arguments.Count != 2)
        {
            throw CreateError($"'{node.FunctionName}' function requires exactly 2 arguments", node.Position);
        }

        var stringExpr = BuildNode(node.Arguments[0]);
        var searchExpr = BuildNode(node.Arguments[1]);

        if (searchExpr.Type != typeof(string))
        {
            throw CreateError($"Second argument to '{node.FunctionName}' must be a string", node.Position);
        }

        // contains(keywords, 'x'): whole-entry match on list properties.
        if (methodName == "Contains" && stringExpr.Type == typeof(IReadOnlyList<string>))
        {
            return Expression.Call(ListContainsMethod, stringExpr, searchExpr);
        }

        if (stringExpr.Type != typeof(string))
        {
            throw CreateError($"First argument to '{node.FunctionName}' must be a string", node.Position);
        }

        var method = typeof(string).GetMethod(methodName, [typeof(string), typeof(StringComparison)])!;
        var comparison = Expression.Constant(StringComparison.OrdinalIgnoreCase);

        // Null-safe: if string is null, return false
        return Expression.Condition(
            Expression.Equal(stringExpr, Expression.Constant(null, typeof(string))),
            Expression.Constant(false),
            Expression.Call(stringExpr, method, searchExpr, comparison)
        );
    }

    private static bool ListContainsIgnoreCase(IReadOnlyList<string>? values, string? value) =>
        values is not null && value is not null && values.Contains(value, StringComparer.OrdinalIgnoreCase);

    private ConditionalExpression BuildToLowerFunction(CallNode node)
    {
        if (node.Arguments.Count != 1)
        {
            throw CreateError($"'{node.FunctionName}' function requires exactly 1 argument", node.Position);
        }

        var stringExpr = BuildNode(node.Arguments[0]);

        if (stringExpr.Type != typeof(string))
        {
            throw CreateError($"Argument to '{node.FunctionName}' must be a string", node.Position);
        }

        var method = typeof(string).GetMethod("ToLowerInvariant", Type.EmptyTypes)!;

        // Null-safe
        return Expression.Condition(
            Expression.Equal(stringExpr, Expression.Constant(null, typeof(string))),
            Expression.Constant(null, typeof(string)),
            Expression.Call(stringExpr, method)
        );
    }

    private ConditionalExpression BuildToUpperFunction(CallNode node)
    {
        if (node.Arguments.Count != 1)
        {
            throw CreateError($"'{node.FunctionName}' function requires exactly 1 argument", node.Position);
        }

        var stringExpr = BuildNode(node.Arguments[0]);

        if (stringExpr.Type != typeof(string))
        {
            throw CreateError($"Argument to '{node.FunctionName}' must be a string", node.Position);
        }

        var method = typeof(string).GetMethod("ToUpperInvariant", Type.EmptyTypes)!;

        // Null-safe
        return Expression.Condition(
            Expression.Equal(stringExpr, Expression.Constant(null, typeof(string))),
            Expression.Constant(null, typeof(string)),
            Expression.Call(stringExpr, method)
        );
    }

    [UnconditionalSuppressMessage(
        "AOT",
        "IL3050:Calling members annotated with 'RequiresDynamicCodeAttribute' may break functionality when AOT compiling",
        Justification = "Nullable<T> is a built-in generic with only a struct constraint; the runtime supports all value-type instantiations without on-the-fly code generation.")]
    private (Expression left, Expression right) UnifyTypes(Expression left, Expression right, BinaryNode node)
    {
        // If types already match, no conversion needed
        if (left.Type == right.Type)
        {
            return (left, right);
        }

        // Handle nullable types
        var leftType = Nullable.GetUnderlyingType(left.Type) ?? left.Type;
        var rightType = Nullable.GetUnderlyingType(right.Type) ?? right.Type;

        // Convert int to double if comparing with double
        if (leftType == typeof(int) && rightType == typeof(double))
        {
            left = ConvertToNullable(left, typeof(double?));
            right = ConvertToNullable(right, typeof(double?));
            return (left, right);
        }

        if (leftType == typeof(double) && rightType == typeof(int))
        {
            left = ConvertToNullable(left, typeof(double?));
            right = ConvertToNullable(right, typeof(double?));
            return (left, right);
        }

        // Handle int comparison with int? or similar
        if (leftType == rightType)
        {
            var nullableType = typeof(Nullable<>).MakeGenericType(leftType);
            return (ConvertToNullable(left, nullableType), ConvertToNullable(right, nullableType));
        }

        // String comparison with raw dictionary value (already string)
        if ((leftType == typeof(string) && rightType == typeof(string)) ||
            (left.Type == typeof(string) && right.Type == typeof(string)))
        {
            return (left, right);
        }

        throw CreateError($"Cannot compare '{left.Type.Name}' with '{right.Type.Name}'", node.Position);
    }

    private static Expression ConvertToNullable(Expression expr, Type targetType)
    {
        if (expr.Type == targetType)
        {
            return expr;
        }

        return Expression.Convert(expr, targetType);
    }

    private static BinaryExpression BuildNullSafeEqual(Expression left, Expression right)
    {
        // For reference types or nullable types, use null-safe comparison
        if (!left.Type.IsValueType || Nullable.GetUnderlyingType(left.Type) is not null)
        {
            return Expression.Equal(left, right);
        }

        return Expression.Equal(left, right);
    }

    private static Expression BuildNullSafeComparison(
        Expression left,
        Expression right,
        Func<Expression, Expression, Expression> comparison)
    {
        // For nullable types, return false if either side is null
        var leftUnderlying = Nullable.GetUnderlyingType(left.Type);
        var rightUnderlying = Nullable.GetUnderlyingType(right.Type);
        var leftNullable = leftUnderlying is not null;
        var rightNullable = rightUnderlying is not null;

        if (!leftNullable && !rightNullable)
        {
            return comparison(left, right);
        }

        // Build: left.HasValue && right.HasValue && comparison(left.Value, right.Value)
        // Implemented with AOT-safe Expression primitives:
        //   nullable.HasValue ≡ (nullable != null)
        //   nullable.Value    ≡ (T)nullable
        // Neither uses string-based property lookup (Expression.Property(_, "...")
        // is annotated [RequiresUnreferencedCode] and breaks under PublishAot on
        // Nullable<T> instantiations whose metadata is trimmed away).
        var conditions = new List<Expression>();

        if (leftNullable)
        {
            conditions.Add(Expression.NotEqual(left, Expression.Constant(null, left.Type)));
        }

        if (rightNullable)
        {
            conditions.Add(Expression.NotEqual(right, Expression.Constant(null, right.Type)));
        }

        var leftValue = leftNullable ? Expression.Convert(left, leftUnderlying!) : left;
        var rightValue = rightNullable ? Expression.Convert(right, rightUnderlying!) : right;

        var compareExpr = comparison(leftValue, rightValue);

        // Combine all conditions with AndAlso
        var combined = conditions.Aggregate(Expression.AndAlso);
        return Expression.AndAlso(combined, compareExpr);
    }

    private FilterParseException CreateError(string message, int position) =>
        new(message, position) { FilterExpression = source };
}

