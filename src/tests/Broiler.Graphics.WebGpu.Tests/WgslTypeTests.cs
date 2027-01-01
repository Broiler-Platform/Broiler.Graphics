using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>From names to the types of everything.</summary>
internal static class WgslTypeTests
{
    /// <summary>Types that can be written in a module, and what they are good for.</summary>
    private static readonly TypeFacts[] Types =
    [
        new("bool", IsConstructible: true, IsShareable: false), new("i32", true, true), new("f16", true, true), new("vec2<f32>", true, true), new("vec3<bool>", true, false), new("mat2x3<f32>", true, true),
        new("atomic<u32>", false, true, Contents.Atomics), new("atomic<vec2u>", false, true, Contents.Atomics | Contents.LongAtomics),
        new("array<f32, 4>", true, true, Contents.Arrays), new("array<bool, 4>", true, false, Contents.Arrays), new("array<atomic<i32>, 4>", false, true, Contents.Arrays | Contents.Atomics),
        new("array<f32>", false, true, Contents.Arrays, Size.AtRuntime), new("array<bool>", false, false, Contents.Arrays, Size.AtRuntime), new("array<atomic<i32>>", false, true, Contents.Arrays | Contents.Atomics, Size.AtRuntime),
        new("array<f32, o>", false, false, Contents.Arrays, Size.WithPipeline), new("array<vec3<f32>, o + 1>", false, false, Contents.Arrays, Size.WithPipeline),
        new("plain", true, true), new("withBool", true, false), new("withArray", true, true, Contents.Arrays), new("withAtomic", false, true, Contents.Atomics),
        new("withLongAtomic", false, true, Contents.Atomics | Contents.LongAtomics), new("withEnd", false, true, Contents.Arrays, Size.AtRuntime), new("nested", false, true, Contents.Arrays | Contents.Atomics),
        new("buffer<16>", false, true, IsBuffer: true), new("buffer", false, true, Size: Size.AtRuntime, IsBuffer: true), new("buffer<o>", false, false, Size: Size.WithPipeline, IsBuffer: true),
        new("texture_2d<f32>", false, false, Size: Size.None), new("texture_depth_cube", false, false, Size: Size.None), new("texture_storage_1d<r32uint, read>", false, false, Size: Size.None),
        new("texture_external", false, false, Size: Size.None), new("sampler", false, false, Size: Size.None), new("sampler_comparison", false, false, Size: Size.None),
        new("ptr<function, f32>", false, false, Size: Size.None), new("ptr<storage, array<f32>, read_write>", false, false, Size: Size.None),
    ];

    private const string TypeHeader = "enable f16; enable atomic_vec2u_min_max; override o : i32; struct plain { a : i32, b : vec2f } struct withBool { a : i32, b : bool } struct withArray { a : array<f32, 2> } "
        + "struct withAtomic { a : atomic<i32> } struct withLongAtomic { a : atomic<vec2u> } struct withEnd { a : i32, b : array<f32> } struct nested { a : array<withAtomic, 2>, b : plain } ";

    [Flags]
    private enum Contents
    {
        None = 0,
        Atomics = 1,
        LongAtomics = 2,
        Arrays = 4,
    }

    /// <summary>When the size of a type is known, if it has one.</summary>
    private enum Size
    {
        WithModule,
        WithPipeline,
        AtRuntime,
        None,
    }

    private sealed record TypeFacts(string Name, bool IsConstructible, bool IsShareable, Contents Contents = Contents.None, Size Size = Size.WithModule, bool IsBuffer = false)
    {
        public bool IsHandle => Name.StartsWith("texture") || Name.StartsWith("sampler");

        public bool IsPointer => Name.StartsWith("ptr");
    }

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("each expression has its type", ExpressionsHaveTypes));
        tests.Add(("each address space has the types that the specification lets it have", AddressSpacesHaveTheirTypes));
        tests.Add(("constants, parameters and results have only types that there can be values of", ValuesHaveTheirTypes));
        tests.Add(("a number without a type of its own gets the one that its place needs", NumbersGetTypes));
        tests.Add(("the specification's example for numbers without a type of their own has the types that its comments say", ExampleHasItsTypes));
        tests.Add(("a value has to have the type that its place needs, and to be known early enough", ValuesFitTheirPlaces));
        tests.Add(("a name stands for a value, a type or a function, and each has its places", NamesHaveTheirPlaces));
        tests.Add(("a type has the template list that it needs", TypesHaveTemplateLists));
        tests.Add(("the sizes of arrays and buffers are numbers, and decide which types are the same", SizesAreNumbers));
        tests.Add(("parts are taken only from what has them", PartsExist));
        tests.Add(("only memory that can be changed gets a new value", StatementsChangeMemory));
        tests.Add(("every statement is looked at, wherever it is", EveryStatementIsLookedAt));
        tests.Add(("a value comes out of memory where one is needed", MemoryIsRead));
        tests.Add(("one mistake makes one problem", MistakesMakeOneProblem));
        tests.Add(("about a name that nobody knows, enough has been said", UnknownNamesAreLeftAlone));
        tests.Add(("the time for types grows with the length of a module, and not faster", LongModulesAreChecked));
    }

    /// <summary>Finds the types in a module in which everything else is right.</summary>
    public static (Module Module, IReadOnlyList<Problem> Problems) FindTypes(string source)
    {
        var list = new ProblemList();
        Module module = Parser.Read(source, (Extensions)~0, list) ?? throw new CheckFailedException($"This does not fit the grammar: {string.Join(" ", list.Problems)} \"{source}\"");
        Declaration[]? order = NameResolver.Resolve(source, module, list);
        Check.Equal("", string.Join(" ", list.Problems), $"Problems before the types are looked at in \"{source}\"");
        TypeChecker.Check(module, order!, list);
        return (module, list.Problems);
    }

    /// <summary>Checks what is wrong with a module. In the source, the place of each problem is between « and ».</summary>
    public static void CheckProblems(string marked, params string[] messages)
    {
        var source = new MarkedSource(marked);
        (_, IReadOnlyList<Problem> problems) = FindTypes(source.Text);
        source.CheckProblems([.. problems.OrderBy(problem => problem.Start)], messages);
    }

    /// <summary>Checks the type of an expression in a module with nothing wrong.</summary>
    /// <param name="type">What it stands for, as a module would write it. A reference has an &amp; in front of the type that is there.</param>
    public static void CheckType(string expression, string type, string header = "", string body = "")
    {
        string source = $"{header} fn test() {{ {body} _ = {expression}; }}";
        (Module module, IReadOnlyList<Problem> problems) = FindTypes(source);
        Check.Equal("", string.Join(" ", problems), $"What is wrong with {source}");
        Expression found = ((AssignmentStatement)((FunctionDeclaration)module.Declarations[^1]).Body.Statements[^1]).Value;
        Check.Equal(type, Show(found.Type), $"The type of {expression}");
    }

    private static void ExpressionsHaveTypes()
    {
        const string header = "struct S { a : i32, b : vec3f, c : array<mat2x3f, 4>, d : atomic<u32> } struct R { b : vec3f } struct T { a : i32, b : vec2u } const two = 2; const half = 0.5; const row = array(1, 2.5, 3); override size = 4u; override scale = 1; "
            + "var<private> v : vec4f; var<private> m : mat4x2f; var<private> t : T; var<workgroup> w : array<u32, size>; @group(0) @binding(0) var<storage, read_write> s : S; @group(0) @binding(1) var<storage> r : array<R>; "
            + "@group(0) @binding(2) var<uniform> u : T; @group(0) @binding(3) var image : texture_2d<i32>; @group(0) @binding(4) var store : texture_storage_3d<rg32uint, read_write>; fn call(a : i32, b : vec3f) -> T { return T(); } ";
        const string body = "var a : array<i32, 3>; let i = 1; let j = 1u; let x = 1.5; let p = &v; let q = &s; let e = &r; let n = vec3(1, 2, 3); const c = vec2(1); var h = half;";
        (string Expression, string Type)[] samples =
        [
            // Numbers, and values that are made of them.
            ("1", "AbstractInt"), ("1.0", "AbstractFloat"), ("1i", "i32"), ("1u", "u32"), ("1f", "f32"), ("0x1p4", "AbstractFloat"), ("true", "bool"), ("(1)", "AbstractInt"), ("vec3(1)", "vec3<AbstractInt>"),
            ("vec2(1, 2.0)", "vec2<AbstractFloat>"), ("vec2(1, 2u)", "vec2<u32>"), ("vec4(vec2(1), 2, 3f)", "vec4<f32>"), ("vec3()", "vec3<AbstractInt>"), ("vec3f()", "vec3<f32>"), ("vec3<u32>(1, 2, 3)", "vec3<u32>"),
            ("mat2x2(1, 2, 3, 4)", "mat2x2<AbstractFloat>"), ("mat2x2f(vec2(1), vec2(2))", "mat2x2<f32>"), ("mat3x2<f32>()", "mat3x2<f32>"), ("T()", "T"), ("T(1, vec2())", "T"),
            ("array(1, 2)", "array<AbstractInt, 2>"), ("array(1, 2.0, 3)", "array<AbstractFloat, 3>"), ("array(1, 2u)", "array<u32, 2>"), ("array(vec2(1), vec2f())", "array<vec2<f32>, 2>"),
            ("array(array(1), array(2f))", "array<array<f32, 1>, 2>"), ("array(T(), T())", "array<T, 2>"), ("array<i32, 2>(1, 2)", "array<i32, 2>"), ("array<f32, two * 2>()", "array<f32, 4>"),
            // As soon as one value is known only later, all numbers get a type of their own.
            ("vec2(1, i)", "vec2<i32>"), ("array(1, i)", "array<i32, 2>"), ("array(1, 2.5, x)", "array<f32, 3>"), ("vec2(1, scale)", "vec2<i32>"), ("select(1, 2, true)", "AbstractInt"), ("select(1, 2, i == 1)", "i32"),
            ("select(1, 2.5, i == 1)", "f32"), ("1 << 2", "AbstractInt"), ("1 << j", "i32"), ("vec2(1) << vec2(j)", "vec2<i32>"), ("ldexp(1, 2)", "AbstractFloat"), ("ldexp(1, i)", "f32"), ("frexp(1)", "__frexp_result_abstract"),
            // Names.
            ("two", "AbstractInt"), ("half", "AbstractFloat"), ("row", "array<AbstractFloat, 3>"), ("size", "u32"), ("scale", "i32"), ("i", "i32"), ("j", "u32"), ("x", "f32"), ("n", "vec3<i32>"), ("c", "vec2<AbstractInt>"),
            ("h", "&f32"), ("v", "&vec4<f32>"), ("t", "&T"), ("image", "&texture_2d<i32>"), ("p", "ptr<private, vec4<f32>>"), ("q.a", "&i32"),
            // Parts of values.
            ("n.x", "i32"), ("n.zy", "vec2<i32>"), ("n.bgr", "vec3<i32>"), ("n.xxyy", "vec4<i32>"), ("c.y", "AbstractInt"), ("c.xyx", "vec3<AbstractInt>"), ("vec2(1, 2.5).x", "AbstractFloat"), ("n[0]", "i32"), ("n[i]", "i32"), ("c[1]", "AbstractInt"),
            ("c[i]", "i32"), ("row[1]", "AbstractFloat"), ("row[i]", "f32"), ("row[1u]", "AbstractFloat"), ("mat2x3(1, 2, 3, 4, 5, 6)[1]", "vec3<AbstractFloat>"), ("mat2x3(1, 2, 3, 4, 5, 6)[j]", "vec3<f32>"), ("mat2x3f()[1][2]", "f32"),
            ("T().a", "i32"), ("T().b.y", "u32"), ("array(T())[0].b", "vec2<u32>"), ("frexp(1).fract", "AbstractFloat"), ("frexp(1).exp", "AbstractInt"), ("frexp(x).exp", "i32"), ("frexp(vec2(x)).exp", "vec2<i32>"), ("modf(vec3(1)).whole", "vec3<AbstractFloat>"),
            ("modf(x).fract", "f32"), ("atomicCompareExchangeWeak(&s.d, 1, 2).old_value", "u32"), ("atomicCompareExchangeWeak(&s.d, 1, 2).exchanged", "bool"), ("atomicCompareExchangeWeak(&s.d, 1, 2)", "__atomic_compare_exchange_result<u32>"),
            // Parts of memory. Several components of a vector at once are a place only where something can be stored.
            ("v.x", "&f32"), ("v[i]", "&f32"), ("v.xy", "&vec2<f32>"), ("v.xy.y", "&f32"), ("v.wzy.yx", "&vec2<f32>"), ("v.xyz[2]", "&f32"), ("t.b.xyxy", "&vec4<u32>"), ("t.b.xyxy.w", "&u32"), ("t.b.xyxy.wz", "&vec2<u32>"), ("t.b.xyxy[3]", "&u32"), ("m[1]", "&vec2<f32>"), ("m[1].x", "&f32"), ("m[i][j]", "&f32"), ("t.b", "&vec2<u32>"), ("a[i]", "&i32"),
            ("s.c[i]", "&mat2x3<f32>"), ("s.c[i][1].z", "&f32"), ("r[i].b", "&vec3<f32>"), ("r[i].b.xy", "vec2<f32>"), ("u.b.yx", "vec2<u32>"), ("u.b.y", "&u32"), ("w[0]", "&u32"),
            // Pointers, and what is behind them. A point or an index follows a pointer by itself.
            ("&v", "ptr<private, vec4<f32>>"), ("&a", "ptr<function, array<i32, 3>>"), ("&a[1]", "ptr<function, i32>"), ("&s.b", "ptr<storage, vec3<f32>, read_write>"), ("&r[0]", "ptr<storage, R, read>"), ("&r", "ptr<storage, array<R>, read>"),
            ("&u", "ptr<uniform, T>"), ("&w", "ptr<workgroup, array<u32, size>>"), ("*p", "&vec4<f32>"), ("(*p).x", "&f32"), ("p.x", "&f32"), ("p.xy", "&vec2<f32>"), ("p[i]", "&f32"), ("q.c[1]", "&mat2x3<f32>"), ("&*p", "ptr<private, vec4<f32>>"),
            ("&(*q).b", "ptr<storage, vec3<f32>, read_write>"), ("e[1].b.zx", "vec2<f32>"),
            // Signs.
            ("-1", "AbstractInt"), ("-two * half", "AbstractFloat"), ("two + i", "i32"), ("two * x", "f32"), ("!(i == 1)", "bool"), ("!(n == n)", "vec3<bool>"), ("~j", "u32"), ("v * 2", "vec4<f32>"), ("m * v", "vec2<f32>"), ("v.xy * m", "vec4<f32>"),
            ("m * transpose(m)", "mat2x2<f32>"), ("n < vec3(2)", "vec3<bool>"), ("i > 1 && j < 2", "bool"), ("v.x + p.y", "f32"), ("*p + v", "vec4<f32>"),
            // Calls.
            ("call(1, vec3(1))", "T"), ("call(two, v.xyz).b", "vec2<u32>"), ("abs(-two)", "AbstractInt"), ("abs(a[0])", "i32"), ("dot(v, v)", "f32"), ("cross(vec3(1), vec3(2))", "vec3<AbstractFloat>"), ("textureLoad(image, vec2(1), 0)", "vec4<i32>"),
            ("textureLoad(store, vec3(1)).xy", "vec2<u32>"), ("textureDimensions(store)", "vec3<u32>"), ("arrayLength(&r)", "u32"), ("workgroupUniformLoad(&t2)", "T"), ("bitcast<vec2<u32>>(v.xy)", "vec2<u32>"), ("all(n == n)", "bool"),
        ];
        foreach ((string expression, string type) in samples)
            CheckType(expression, type, header + "var<workgroup> t2 : T;", body);
    }

    private static void AddressSpacesHaveTheirTypes()
    {
        foreach (TypeFacts type in Types)
        {
            bool isPlain = type is { Size: not Size.None, IsBuffer: false };
            bool hasFixedSize = type.Size == Size.WithModule;
            (string Space, string Access, bool CanHave, bool CanPoint)[] spaces =
            [
                ("function", "", type.IsConstructible, type.IsConstructible),
                ("private", "", type.IsConstructible, type.IsConstructible),
                // A pointer can also be to a part of a buffer, and that can have any size.
                ("workgroup", "", type.Size is Size.WithModule or Size.WithPipeline && (type.Contents & Contents.LongAtomics) == 0, type.Size != Size.None && (type.Contents & Contents.LongAtomics) == 0),
                ("uniform", "", type.IsShareable && hasFixedSize && (type.IsConstructible || type.IsBuffer), type.IsShareable && (type.Contents & Contents.Atomics) == 0),
                ("storage", ", read_write", type.IsShareable, type.IsShareable),
                ("storage", ", read", type.IsShareable && (type.Contents & Contents.Atomics) == 0, type.IsShareable && (type.Contents & Contents.Atomics) == 0),
                ("storage", "", type.IsShareable && (type.Contents & Contents.Atomics) == 0, type.IsShareable && (type.Contents & Contents.Atomics) == 0),
                ("immediate", "", type.IsShareable && type.IsConstructible && (type.Contents & Contents.Arrays) == 0, type.IsShareable && type.IsConstructible && (type.Contents & Contents.Arrays) == 0),
            ];
            Check.True(isPlain || !type.IsConstructible, $"The facts about {type} go together.");
            foreach ((string space, string access, bool canHave, bool canPoint) in spaces)
            {
                Accept(space == "function" ? $"fn f() {{ var a : {type.Name}; }}" : $"var<{space}{access}> a : {type.Name};", canHave);
                Accept($"alias a = ptr<{space}, {type.Name}{access}>;", canPoint);
                Accept($"fn f(a : ptr<{space}, {type.Name}{access}>) {{ }}", canPoint);
            }

            Accept($"var a : {type.Name};", type.IsHandle);
            Accept($"fn f() {{ var<function> a : {type.Name}; }}", type.IsConstructible);
        }
    }

    private static void ValuesHaveTheirTypes()
    {
        foreach (TypeFacts type in Types)
        {
            bool canPass = type.IsConstructible || type.IsPointer || type.IsHandle;
            Accept($"fn f(a : {type.Name}) {{ }}", canPass);
            Accept($"fn f(a : {type.Name}) {{ let b : {type.Name} = a; let c = a; _ = a; }}", canPass);
            Accept($"fn f() -> {type.Name} {{ return f0(); }} fn f0() -> {type.Name} {{ loop {{ }} }}", type.IsConstructible);
            Accept($"const a = {type.Name}();", type.IsConstructible);
            Accept($"const a : {type.Name} = {type.Name}();", type.IsConstructible);
            Accept($"override a : {type.Name};", type.Name is "bool" or "i32" or "f16");

            // What an array or a structure can have in it.
            bool canBePart = type is { Size: Size.WithModule, IsBuffer: false };
            Accept($"alias a = array<{type.Name}, 2>;", canBePart);
            Accept($"alias a = array<{type.Name}>;", canBePart);
            Accept($"struct a {{ a : {type.Name}, b : i32 }}", canBePart);
            Accept($"struct a {{ a : i32, b : {type.Name} }}", canBePart || type.Name is "array<f32>" or "array<bool>" or "array<atomic<i32>>");
        }
    }

    private static void NumbersGetTypes()
    {
        // All conversions that there are, with what each costs. These are in the order in which the specification has them.
        (Scalars Source, Scalars Target, int Rank)[] conversions =
        [
            (Scalars.AbstractFloat, Scalars.F32, 1), (Scalars.AbstractFloat, Scalars.F16, 2), (Scalars.AbstractInt, Scalars.I32, 3), (Scalars.AbstractInt, Scalars.U32, 4),
            (Scalars.AbstractInt, Scalars.AbstractFloat, 5), (Scalars.AbstractInt, Scalars.F32, 6), (Scalars.AbstractInt, Scalars.F16, 7),
        ];
        Scalars[] all = [Scalars.AbstractInt, Scalars.I32, Scalars.U32, Scalars.AbstractFloat, Scalars.F32, Scalars.F16, Scalars.Bool];
        foreach (Scalars source in all)
        {
            foreach (Scalars target in all)
            {
                int? rank = source == target ? 0 : conversions.Where(one => one.Source == source && one.Target == target).Select(one => (int?)one.Rank).SingleOrDefault();
                Check.Equal(rank, Conversion.FindRank(source, target), $"What it costs to make {target} out of {source}");
                Check.Equal(rank is not null, (Conversion.GetTargets(source) & target) != 0, $"Whether {source} can become {target}");

                // Types that are made of them can become each other as well, if everything else is the same.
                Func<Scalars, WgslType>[] makers =
                [
                    scalar => new ScalarType(scalar), scalar => new VectorType(3, scalar), scalar => new MatrixType(2, 3, scalar), scalar => new ArrayType(new VectorType(2, scalar), new Count(4, null)),
                    scalar => new ResultType(ResultKind.Modf, new VectorType(2, scalar)),
                ];
                foreach (var make in makers)
                {
                    Check.Equal(rank is not null, Conversion.IsPossible(make(source), make(target)), $"Whether {make(source)} can become {make(target)}");
                    foreach (var other in makers.Where(other => other != make))
                        Check.True(!Conversion.IsPossible(make(source), other(target)), $"{make(source)} cannot become {other(target)}.");
                }
            }
        }

        Check.True(!Conversion.IsPossible(new VectorType(2, Scalars.AbstractInt), new VectorType(3, Scalars.I32)), "A vector keeps its size.");

        // What becomes of the 1 in its place. Without a need, it is i32, and a number with a point is f32.
        (string Source, string Type)[] places =
        [
            ("const a = #;", "AbstractInt"), ("const a : u32 = #;", "u32"), ("const a : f16 = #;", "f16"), ("override a = #;", "i32"), ("override a : f32 = #;", "f32"), ("var<private> a = #;", "i32"), ("var<private> a : vec2u = vec2(#);", "AbstractInt"),
            ("fn f() { let a = #; }", "i32"), ("fn f() { var a : f32 = #; }", "f32"), ("fn f() { var a : f32; a = #; }", "f32"), ("fn f() { var a : f32; a += #; }", "f32"), ("fn f() { var a : vec2u; a *= #; }", "u32"), ("fn f() { _ = #; }", "AbstractInt"),
            ("fn f() -> u32 { return #; }", "u32"), ("fn f(a : f16) { } fn g() { f(#); }", "f16"), ("struct s { a : i32, b : f32 } const a = s(0, #);", "f32"), ("const a = array<u32, 2>(0, #);", "u32"), ("const a = array(#, 2.5);", "AbstractFloat"),
            ("fn f(a : array<i32, 4>) { _ = a[#]; }", "i32"), ("alias a = array<i32, #>;", "i32"), ("alias a = buffer<4 * #>;", "AbstractInt"), ("struct s { @align(#) @size(8) a : i32 }", "i32"), ("@compute @workgroup_size(4u, #) fn f() { }", "u32"),
            ("fn f(a : u32) { switch a { case # { } default { } } }", "u32"), ("fn f() { switch # { case 2u { } default { } } }", "u32"), ("fn f() { switch # { case 2 { } default { } } }", "i32"), ("fn f(a : f32) { _ = a + #; }", "f32"),
            ("fn f(a : u32) { _ = a << #; }", "u32"), ("fn f(a : u32) { _ = # << a; }", "i32"), ("fn f(a : f32) { _ = max(a, #); }", "f32"), ("fn f(a : bool) { _ = select(#, 2.5, a); }", "f32"),
        ];
        foreach ((string source, string type) in places)
        {
            (Module module, IReadOnlyList<Problem> problems) = FindTypes("enable f16; " + source.Replace('#', '1'));
            Check.Equal("", string.Join(" ", problems), $"What is wrong with {source}");
            Expression number = WgslParserTests.FindParts(module.Declarations).OfType<Expression>().Single(part => part.Start == source.IndexOf('#') + 12 && part is LiteralExpression);
            Check.Equal("AbstractInt", $"{number.Type}", $"The type of the number in {source}");
            Check.Equal(type, $"{number.TargetType}", $"What the number becomes in {source}");
        }
    }

    private static void ExampleHasItsTypes()
    {
        // From the section on abstract numeric types. What is wrong there only because of its value is left out, because that is not about types.
        (string Statement, string Type)[] statements =
        [
            ("var u32_1 = 1u;", "u32"), ("var i32_1 = 1i;", "i32"), ("var f32_1 = 1f;", "f32"), ("let some_i32 = 1;", "i32"), ("var i32_from_type : i32 = 1;", "i32"), ("var u32_from_type : u32 = 1;", "u32"),
            ("var f32_promotion : f32 = 1;", "f32"), ("var u32_from_expr = 1 + u32_1;", "u32"), ("var i32_from_expr = 1 + i32_1;", "i32"), ("let u32_large : u32 = 2147483649;", "u32"), ("let i32_min = -2147483648;", "i32"),
            ("var u32_expr1 = (1 + (1 + (1 + (1 + 1)))) + 1u;", "u32"), ("var u32_expr2 = 1u + (1 + (1 + (1 + (1 + 1))));", "u32"), ("var u32_expr3 = (1 + (1 + (1 + (1u + 1)))) + 1;", "u32"),
            ("var u32_expr4 = 1 + (1 + (1 + (1 + (1u + 1))));", "u32"), ("let i32_clamp = clamp(1, -5, 5);", "i32"), ("let u32_clamp = clamp(5, 0, u32_from_expr);", "u32"), ("let f32_clamp = clamp(0, f32_1, 1);", "f32"),
            ("let f32_promotion1 = 1.0 + 2 + 3 + 4;", "f32"), ("let f32_promotion2 = 2 + 1.0 + 3 + 4;", "f32"), ("let f32_promotion3 = 1f + ((2 + 3) + 4);", "f32"), ("let f32_promotion4 = ((2 + (3 + 1f)) + 4);", "f32"),
            ("let out_and_in_again = (0x1ffffffff / 8);", "i32"),
        ];
        string right = string.Concat(statements.Select(statement => $"{statement.Statement}\n"));
        (Module module, IReadOnlyList<Problem> problems) = FindTypes($"fn f() {{ {right} }}");
        Check.Equal("", string.Join(" ", problems), "What is wrong with the example");
        foreach (((string statement, string type), Statement found) in statements.Zip(((FunctionDeclaration)module.Declarations[0]).Body.Statements))
        {
            WgslType resolved = ((DeclarationStatement)found).Declaration.ResolvedType!;
            Check.Equal(type, $"{resolved}", $"The type of {statement}");
            Check.Equal(statement.StartsWith("var"), resolved is ReferenceType { Space: AddressSpace.Function, Access: Access.ReadWrite }, $"Whether this is a variable: {statement}");
        }

        CheckProblems($"fn f() {{ {right} var u32_neg = «-1u»; var i32_demotion : i32 = «1.0»; let mismatch : u32 = «1.0»; let ambiguous_clamp = «clamp(1u, 0, 1i)»; let some_f32 : f32 = «some_i32»; }}",
            "'-' does not work with 'u32'.", "This has the type 'AbstractFloat', and it has to be 'i32'.", "This has the type 'AbstractFloat', and it has to be 'u32'.",
            "There is no 'clamp' for (u32, AbstractInt, i32). What comes closest:\n  clamp(e: T, low: T, high: T) -> T, where S is AbstractInt, AbstractFloat, i32, u32, f32, or f16; T is S or vecN<S>",
            "This has the type 'i32', and it has to be 'f32'.");
    }

    private static void ValuesFitTheirPlaces()
    {
        (string Marked, string Message)[] samples =
        [
            ("const a : i32 = «1.5»;", "This has the type 'AbstractFloat', and it has to be 'i32'."), ("const a : vec2f = «vec2i()»;", "This has the type 'vec2<i32>', and it has to be 'vec2<f32>'."),
            ("override a : u32 = «true»;", "This has the type 'bool', and it has to be 'u32'."), ("struct s { a : i32 } struct t { a : i32 } const a : s = «t(1)»;", "This has the type 't', and it has to be 's'."), ("var<private> a : f32 = «1i»;", "This has the type 'i32', and it has to be 'f32'."), ("fn f() { let a : u32 = «1i»; }", "This has the type 'i32', and it has to be 'u32'."),
            ("fn f() { var a : array<f32, 2> = «array(1, 2, 3)»; }", "This has the type 'array<AbstractInt, 3>', and it has to be 'array<f32, 2>'."), ("var<private> a : i32; fn f() { let b : ptr<function, i32> = «&a»; }", "This has the type 'ptr<private, i32>', and it has to be 'ptr<function, i32>'."),
            ("override «a»;", "'a' needs a type or a value."), ("var<private> «a»;", "'a' needs a type or a value."), ("fn f() { var «a»; }", "'a' needs a type or a value."),
            ("override a = «vec2(1)»;", "An override can have only a scalar type, and not 'vec2<i32>'."), ("override a : «vec2f» = vec2f();", "An override can have only a scalar type, and not 'vec2<f32>'."),
            ("fn f() { var a = 1; const b = «&a»; }", "A const can have only a constructible type, and not 'ptr<function, i32>'."), ("fn f(a : ptr<storage, array<i32>>) { let b = «*a»; }", "A let can have only a constructible type, or a pointer, a texture or a sampler, and not 'array<i32>'."),
            ("const a = «b»; var<private> b = 1;", "'b' is not known when the module is created, and that is necessary here."), ("const a = 1 + «b»; override b = 1;", "'b' is not known when the module is created, and that is necessary here."),
            ("override a = -(«b» + 1); var<private> b = 1;", "'b' is known only while the shader runs, and that is too late here."), ("var<private> a = vec2(1, «b»); var<private> b = 1;", "'b' is known only while the shader runs, and that is too late here."),
            ("const a = «f(1)»; fn f(a : i32) -> i32 { return a; }", "The result of 'f' is not known when the module is created, and that is necessary here."), ("const a = abs(«f()»); fn f() -> i32 { return 1; }", "The result of 'f' is not known when the module is created, and that is necessary here."),
            ("const a = «dpdx(1)»;", "The result of 'dpdx' is not known when the module is created, and that is necessary here."), ("enable subgroups; override a = 1; var<private> b = «subgroupAdd(1)»;", "The result of 'subgroupAdd' is known only while the shader runs, and that is too late here."),
            ("fn f(a : i32) { const b = array(1, 2)[«a»]; }", "'a' is not known when the module is created, and that is necessary here."), ("fn f(a : vec2i) { const b = «a».x; }", "'a' is not known when the module is created, and that is necessary here."),
            ("fn f(a : ptr<function, i32>) { const b = *«a»; }", "'a' is not known when the module is created, and that is necessary here."), ("var<private> a : vec4i; fn f() { const b = -(&«a»).x; }", "'a' is not known when the module is created, and that is necessary here."),
            ("fn f() { let a = 1; const_assert «a» == 1; }", "'a' is not known when the module is created, and that is necessary here."), ("const_assert «1»;", "A condition has to be 'bool', and not 'AbstractInt'."),
            ("fn f() { if «1» { } }", "A condition has to be 'bool', and not 'AbstractInt'."), ("fn f(a : bool) { if a { } else if «vec2(a)» { } }", "A condition has to be 'bool', and not 'vec2<bool>'."), ("fn f() { while «1» { } }", "A condition has to be 'bool', and not 'AbstractInt'."),
            ("fn f() { for (; «1»; ) { } }", "A condition has to be 'bool', and not 'AbstractInt'."), ("fn f() { loop { continuing { break if «1»; } } }", "A condition has to be 'bool', and not 'AbstractInt'."),
            ("fn f() { switch «true» { default { } } }", "This has the type 'bool', and it has to be 'i32'."), ("fn f() { switch «1.5» { default { } } }", "This has the type 'AbstractFloat', and it has to be 'i32'."), ("fn f(a : u32) { switch a { case «1i» { } default { } } }", "This has the type 'i32', and it has to be 'u32'."),
            ("fn f(a : u32) { switch a { case 1, «a» { } default { } } }", "'a' is not known when the module is created, and that is necessary here."),
            ("fn f() { return «1»; }", "'f' has no return type. So it cannot return a value."), ("fn f() -> i32 { «return»; }", "'f' has to return a value."), ("fn f() -> i32 { return «1.5»; }", "This has the type 'AbstractFloat', and it has to be 'i32'."),
            ("fn f(a : i32, b : f32) { } fn g() { f(1, «1i»); }", "'b' has to be 'f32', and this is 'i32'."), ("fn f(a : i32, b : f32) { } fn g() { «f(1)»; }", "'f' takes 2 values, and here is 1."), ("fn f(a : i32) { } fn g() { «f(1, 2)»; }", "'f' takes 1 value, and here are 2."),
            ("fn f(a : ptr<function, f32>) { } fn g() { var a = 1; f(«&a»); }", "'a' has to be 'ptr<function, f32>', and this is 'ptr<function, i32>'."),
            ("struct s { a : i32, b : f32 } const a = «s(1)»;", "'s' takes 2 values, and here is 1."), ("struct s { a : i32, b : f32 } const a = s(1, «2i»);", "This has the type 'i32', and it has to be 'f32'."),
            ("const a = «array<i32, 2>(1, 2, 3)»;", "'array<i32, 2>' takes 2 values, and here are 3."), ("const a = «array<i32, 2000000000>(1, 2)»;", "'array<i32, 2000000000>' takes 2000000000 values, and here are 2."), ("const a = array<i32, 2>(1, «2.5»);", "This has the type 'AbstractFloat', and it has to be 'i32'."),
            ("const a = «array(1, true)»;", "The elements of an array have to have the same type, and not 'AbstractInt' and 'bool'."), ("const a = «array(1i, 2u, 3i, 4f, true)»;", "The elements of an array have to have the same type, and not 'i32' and 'u32' and 'f32'."),
            ("const a = «array()»;", "'array' needs a template list here, because there are no elements that could tell its type."), ("fn f(a : ptr<function, i32>) { _ = «array(a, a)»; }", "'ptr<function, i32>' is not constructible. So there are no arrays of it that are a value."),
            ("const a = «atomic<i32>()»;", "'atomic<i32>' is not constructible. So there are no values of it."), ("const a = «sampler()»;", "'sampler' is not constructible. So there are no values of it."), ("const a = «array<i32>(1, 2)»;", "'array<i32>' is not constructible. So there are no values of it."),
            ("override a = 2; fn f() { _ = «array<i32, a>()»; }", "'array<i32, a>' is not constructible. So there are no values of it."), ("struct s { a : atomic<i32> } fn f() { _ = «s()»; }", "'s' is not constructible. So there are no values of it."),
            ("@group(«1.5») @binding(0) var a : sampler;", "This has the type 'AbstractFloat', and it has to be 'i32'."), ("override a = 1; struct s { @size(«a») a : i32 }", "'a' is not known when the module is created, and that is necessary here."),
            ("var<private> a = 1; @compute @workgroup_size(«a») fn f() { }", "'a' is known only while the shader runs, and that is too late here."), ("@compute @workgroup_size(1u, «1i») fn f() { }", "This has the type 'i32', and it has to be 'u32'."),
            ("fn f(@location(«true») a : i32) -> @location(0) i32 { return a; }", "This has the type 'bool', and it has to be 'i32'."), ("fn f() -> @location(«true») i32 { return 1; }", "This has the type 'bool', and it has to be 'i32'."),
        ];
        foreach ((string marked, string message) in samples)
            CheckProblems(marked, message);

        // In all of these, the types fit, and the values are known in time.
        string[] rightSamples =
        [
            "override a = 1; var<private> b = a; override c = a + d; const d = 2; @compute @workgroup_size(a) fn f() { }", "override a = 1; var<workgroup> b : array<i32, a + 1>;", "const a = 2; var<private> b : array<i32, a>;",
            "fn f() -> i32 { return 1; } fn g() { var a : i32 = f(); let b = a; const c = 1; const_assert c == 1; }", "const_assert true;", "fn f(a : bool) { if a { } else if !a { } while a { } for (; a; ) { } loop { continuing { break if a; } } }",
            "fn f() { return; }", "fn f(a : u32) { switch a { case 1, 2u { } default { } } switch i32(a) { case 1 { } default { } } }", "@group(0) @binding(0) var t : texture_2d<f32>; fn f() { let a = t; g(a); } fn g(a : texture_2d<f32>) { }",
            // A pointer to a buffer can become one to a smaller one, or to one without a size.
            "@group(0) @binding(0) var<storage> a : buffer<16>; fn f(a : ptr<storage, buffer>) { } fn g(a : ptr<storage, buffer<12>>) { f(a); } fn h() { f(&a); g(&a); }",
            "override o = 16; var<workgroup> a : buffer<o>; fn f(a : ptr<workgroup, buffer>) { } fn g(a : ptr<workgroup, buffer<o>>) { } fn h() { f(&a); g(&a); }",
        ];
        foreach (string source in rightSamples)
            CheckProblems(source);

        const string buffer = "@group(0) @binding(0) var<storage> a : buffer<16>; override o = 16; fn f(a : ptr<storage, buffer<32>>) { } fn g(a : ptr<uniform, buffer>) { } fn h(a : ptr<workgroup, buffer<o>>) { } var<workgroup> w : buffer<32>; ";
        CheckProblems(buffer + "fn test() { f(«&a»); }", "'a' has to be 'ptr<storage, buffer<32>, read>', and this is 'ptr<storage, buffer<16>, read>'.");
        CheckProblems(buffer + "fn test() { g(«&a»); }", "'a' has to be 'ptr<uniform, buffer>', and this is 'ptr<storage, buffer<16>, read>'.");
        CheckProblems(buffer + "fn test() { h(«&w»); }", "'a' has to be 'ptr<workgroup, buffer<o>>', and this is 'ptr<workgroup, buffer<32>>'.");
        // Only calls do that, and no other place.
        CheckProblems(buffer + "fn test() { let p : ptr<storage, buffer> = «&a»; }", "This has the type 'ptr<storage, buffer<16>, read>', and it has to be 'ptr<storage, buffer, read>'.");
    }

    private static void NamesHaveTheirPlaces()
    {
        const string header = "struct s { a : i32 } alias t = i32; fn f(a : i32) -> i32 { return a; } const c = 1; var<private> v = 1; ";
        (string Name, string Kind, bool IsCallable, bool IsType)[] names =
        [
            ("s", "a type", true, true), ("t", "a type", true, true), ("f", "a function", true, false), ("c", "a constant", false, false), ("v", "a variable", false, false), ("i32", "a type", true, true), ("vec2f", "a type", true, true),
            ("vec2", "a type", true, true), ("abs", "a built-in function", true, false), ("read", "an access mode", false, false), ("private", "an address space", false, false), ("rgba8unorm", "a texel format", false, false),
        ];
        foreach ((string name, string kind, bool isCallable, bool isType) in names)
        {
            if (kind is not ("a constant" or "a variable"))
                CheckProblems($"{header} fn test() {{ _ = «{name}»; let b = 1 + «{name}»; }}", [.. Enumerable.Repeat($"'{name}' is {kind}, and there has to be a value here.", 2)]);
            if (!isType)
                CheckProblems($"{header} alias b = «{name}»; var<private> c2 : vec2<«{name}»>;", [.. Enumerable.Repeat($"'{name}' is {kind}, and there has to be a type here.", 2)]);
            if (!isCallable)
                CheckProblems($"{header} fn test() {{ _ = «{name}»(1); «{name}»(1); }}", [.. Enumerable.Repeat($"'{name}' is {kind}, and cannot be called.", 2)]);
        }

        CheckProblems("fn f(a : i32) { _ = «a»(1); let b : «a» = 1; }", "'a' is a parameter, and cannot be called.", "'a' is a parameter, and there has to be a type here.");
        CheckProblems("alias a = array<«1», 2>; alias b = vec2<«1 + 1»>;", "This is a value, and there has to be a type here.", "This is a value, and there has to be a type here.");

        // Whatever a module declares hides the name that WGSL has.
        CheckProblems("const abs = 1; const a = abs + 1; fn f() { let private = 1; _ = private; let vec2f = 2; _ = vec2f; }");
        CheckProblems("struct private { a : i32 } var<«private»> a : i32;", "There has to be an address space here.");
        CheckProblems("const read = 1; var<storage, «read»> a : i32;", "There has to be an access mode here.");
        CheckProblems("alias rgba8unorm = i32; var a : texture_storage_2d<«rgba8unorm», write>;", "There has to be a texel format here.");
        CheckProblems("var<«read»> a : i32; var<storage, «private»> b : i32; var c : texture_storage_2d<«f32», «rgba8unorm»>;", "There has to be an address space here.", "There has to be an access mode here.", "There has to be a texel format here.", "There has to be an access mode here.");
        CheckProblems("var<«1»> a : i32; var<«private<i32>»> b : i32;", "There has to be an address space here.", "There has to be an address space here.");
    }

    private static void TypesHaveTemplateLists()
    {
        (string Marked, string Message)[] samples =
        [
            ("alias a = «vec2»;", "'vec2' needs a template list with 1 part, and this one has 0."), ("alias a = «vec2<f32, f32>»;", "'vec2' needs a template list with 1 part, and this one has 2."), ("alias a = «mat2x2»;", "'mat2x2' needs a template list with 1 part, and this one has 0."),
            ("alias a = «array»;", "'array' needs a template list with 1 or 2 parts, and this one has 0."), ("alias a = «array<i32, 2, 2>»;", "'array' needs a template list with 1 or 2 parts, and this one has 3."), ("alias a = «atomic»;", "'atomic' needs a template list with 1 part, and this one has 0."),
            ("alias a = «ptr<function>»;", "'ptr' needs a template list with 2 or 3 parts, and this one has 1."), ("alias a = «buffer<1, 2>»;", "'buffer' needs a template list with 0 or 1 part, and this one has 2."), ("alias a = «texture_2d»;", "'texture_2d' needs a template list with 1 part, and this one has 0."),
            ("alias a = «texture_storage_2d<rgba8unorm>»;", "'texture_storage_2d' needs a template list with 2 parts, and this one has 1."),
            ("alias a = «i32<f32>»;", "'i32' cannot have a template list."), ("alias a = «vec2f<f32>»;", "'vec2f' cannot have a template list."), ("alias a = i32; alias b = «a<i32>»;", "'a' cannot have a template list."), ("struct s { a : i32 } alias b = «s<i32>»;", "'s' cannot have a template list."),
            ("const a = 1; const b = «a<i32>»;", "'a' cannot have a template list."), ("fn f() { } fn g() { «f<i32>»(); }", "'f' cannot have a template list."), ("const a = «abs<i32>»(1);", "'abs' cannot have a template list."), ("const a = «bitcast»(1);", "'bitcast' needs a template list with 1 part, and this one has 0."),
            ("const a = «i32<i32>»(1);", "'i32' cannot have a template list."), ("const a = «atomic»(1);", "'atomic' needs a template list with 1 part, and this one has 0."),
            ("alias a = vec3<«vec2f»>;", "There is no 'vec3' of 'vec2<f32>'."), ("alias a = mat2x2<«i32»>;", "There is no 'mat2x2' of 'i32'."), ("alias a = mat2x2<«bool»>;", "There is no 'mat2x2' of 'bool'."), ("alias a = atomic<«f32»>;", "There is no 'atomic' of 'f32'."), ("alias a = atomic<«vec3u»>;", "There is no 'atomic' of 'vec3<u32>'."), ("enable atomic_vec2u_min_max; alias a = atomic<«vec2f»>;", "There is no 'atomic' of 'vec2<f32>'."),
            ("alias a = texture_2d<«bool»>;", "There is no 'texture_2d' of 'bool'."), ("enable f16; alias a = texture_cube<«f16»>;", "There is no 'texture_cube' of 'f16'."), ("alias a = texture_multisampled_2d<«vec4f»>;", "There is no 'texture_multisampled_2d' of 'vec4<f32>'."),
            ("alias a = array<«sampler», 2>;", "An array cannot have elements of the type 'sampler'."), ("alias a = array<«array<i32>»>;", "An array cannot have elements of the type 'array<i32>'."), ("struct s { a : «array<i32>», b : i32 }", "Only the last member can be an array without a size."),
            ("struct s { a : «texture_2d<f32>» }", "A member cannot have the type 'texture_2d<f32>'."), ("struct s { a : array<i32> } struct t { a : i32, b : «s» }", "A member cannot have the type 's'."),
            ("var<storage, «write»> a : i32;", "Memory in the address space 'storage' is either 'read' or 'read_write'."), ("var<private, «read_write»> a : i32;", "Only the address space 'storage' can have an access mode, and not 'private'."), ("alias a = ptr<uniform, i32, «read»>;", "Only the address space 'storage' can have an access mode, and not 'uniform'."),
            ("var<storage, read, «read»> a : i32;", "Behind 'var', there can be only an address space and an access mode."), ("fn f() { var<«private»> a : i32; }", "A variable in a function cannot be in the address space 'private'."), ("var<«function»> a : i32;", "Only variables in functions can be in the address space 'function'."),
            ("var a : «i32»;", "Only textures and samplers need no address space. 'i32' needs one, such as 'private'."), ("«var a = 1»;", "Only textures and samplers need no address space. 'i32' needs one, such as 'private'."), ("var<workgroup> a : i32 = «1»;", "A variable in the address space 'workgroup' cannot have a value here."), ("var a : sampler = «b»; var b : sampler;", "Textures and samplers cannot have a value here."),
            ("fn f(a : ptr<storage, buffer>) { _ = bufferView<«bool»>(a, 0); }", "No buffer can be seen as 'bool'. It is not host-shareable, or has no parts."), ("fn f(a : ptr<storage, buffer>) { _ = bufferView<«buffer»>(a, 0); }", "No buffer can be seen as 'buffer'. It is not host-shareable, or has no parts."),
            ("fn f(a : ptr<storage, buffer>) { _ = bufferView<«atomic<u32>»>(a, 0); }", "No buffer can be seen as 'atomic<u32>'. It has atomics."), ("fn f(a : ptr<storage, buffer>) { _ = bufferArrayView<«f32»>(a, 0, 4); }", "No buffer can be seen as 'f32'. It has a fixed size. That is what 'bufferView' is for."),
        ];
        foreach ((string marked, string message) in samples)
            CheckProblems(marked, message);

        // Why memory cannot have a type.
        (string Marked, string Reason)[] reasons =
        [
            ("var<private> a : «atomic<u32>»;", "'atomic<u32>' cannot be in the address space 'private'. It is not constructible."), ("fn f() { var a : «array<i32>»; }", "'array<i32>' cannot be in the address space 'function'. It is not constructible."), ("var<uniform> a : «bool»;", "'bool' cannot be in the address space 'uniform'. It is not host-shareable."),
            ("var<storage> a : «bool»;", "'bool' cannot be in the address space 'storage'. It is not host-shareable."), ("var<immediate> a : «array<i32, 2>»;", "'array<i32, 2>' cannot be in the address space 'immediate'. There can be no arrays."), ("var<uniform> a : «atomic<u32>»;", "'atomic<u32>' cannot be in the address space 'uniform'. There can be no atomics."),
            ("var<storage> a : «atomic<u32>»;", "'atomic<u32>' cannot be in the address space 'storage'. Atomics need the access mode 'read_write'."), ("enable atomic_vec2u_min_max; var<workgroup> a : «atomic<vec2u>»;", "'atomic<vec2<u32>>' cannot be in the address space 'workgroup'. Atomics with 64 bits can only be in 'storage'."),
            ("var<workgroup> a : «array<i32>»;", "'array<i32>' cannot be in the address space 'workgroup'. Its size is not known."), ("var<uniform> a : «buffer»;", "'buffer' cannot be in the address space 'uniform'. Its size is not known."), ("var<private> a : «sampler»;", "'sampler' cannot be in the address space 'private'. Textures and samplers have none."),
            ("alias a = ptr<function, «ptr<function, i32>»>;", "'ptr<function, i32>' cannot be in the address space 'function'. Pointers have none."), ("alias a = ptr<private, «texture_2d<f32>»>;", "'texture_2d<f32>' cannot be in the address space 'private'. Textures and samplers have none."),
        ];
        foreach ((string marked, string reason) in reasons)
            CheckProblems(marked, reason);
    }

    private static void SizesAreNumbers()
    {
        // All these are 6. Whoever writes a size like this gets the same type.
        string[] sizes = ["6", "6i", "6u", "0x6", "six", "2 * 3", "7 - 1", "1 + 5u", "13 / 2", "20 % 7", "-(-6)", "u32(6)", "i32(6u)", "(six)", "six * two / two", "(two + 1) * 2"];
        foreach (string size in sizes)
        {
            (Module module, _) = FindTypes($"const six = 6; const two = 2i; const a = array<f32, {size}>();");
            Check.Equal("array<f32, 6>", $"{module.Declarations[^1].ResolvedType}", $"The type with the size {size}");
        }

        CheckProblems("const six = 6i; const also = six; var<private> a : array<i32, 6> = array<i32, also>(); fn f(a : array<i32, 6u>) { } fn g() { f(a); }");
        // If a pipeline can change the size, only the same name makes the same type.
        const string header = "override n = 4; override m = 4; var<workgroup> a : array<i32, n>; fn f(a : ptr<workgroup, array<i32, n>>) { } ";
        CheckProblems(header + "fn g() { f(&a); }");
        foreach (string size in new[] { "m", "n + 0", "(n)", "4" })
        {
            string type = size switch { "m" => "m", "4" => "4", _ => "…" };
            CheckProblems($"{header} var<workgroup> b : array<i32, {size}>; fn g() {{ f(«&b»); }}", $"'a' has to be 'ptr<workgroup, array<i32, n>>', and this is 'ptr<workgroup, array<i32, {type}>>'.");
        }

        (string Marked, string Message)[] samples =
        [
            ("alias a = array<i32, «0»>;", "A size has to be at least 1, and not 0."), ("const n = 1; alias a = array<i32, «n - 2»>;", "A size has to be at least 1, and not -1."), ("alias a = buffer<«0»>;", "A size has to be at least 1, and not 0."),
            ("alias a = array<i32, «1.5»>;", "A size has to be a whole number, and not 'AbstractFloat'."), ("alias a = array<i32, «true»>;", "A size has to be a whole number, and not 'bool'."), ("alias a = array<i32, «vec2(1)»>;", "A size has to be a whole number, and not 'vec2<AbstractInt>'."),
            ("alias a = array<i32, «i32»>;", "'i32' is a type, and there has to be a value here."), ("fn f(a : i32) { var b : array<i32, «a»>; }", "'a' is known only while the shader runs, and that is too late here."),
            ("alias a = buffer<«6»>;", "The size of a buffer has to be a multiple of 4."), ("enable f16; alias a = buffer<«5»>;", "The size of a buffer has to be a multiple of 2."),
        ];
        foreach ((string marked, string message) in samples)
            CheckProblems(marked, message);
        CheckProblems("enable f16; alias a = buffer<6>; alias b = buffer;");

        // Until all constants can be calculated, a size that is made in another way is not known. Then nothing is said about it.
        foreach (string size in new[] { "vec2(6).x", "max(5, 6)", "i32(6.0)", "9223372036854775807 + 1", "1 / 0", "u32(-1)", "4294967296 * 4294967296", "(-9223372036854775807 - 1) / -1", "-(-9223372036854775807 - 1)" })
            CheckProblems($"const a = array<f32, {size}>(); var<private> b : array<i32, 6> = a;");

        // There is a limit to how many types can be in each other, because whoever goes through a type needs one. An alias makes it easy to have many.
        string nested = string.Concat(Enumerable.Range(1, 254).Select(i => $"alias a{i} = array<a{i - 1}, 1>; "));
        CheckProblems($"alias a0 = vec2f; {nested}");
        CheckProblems($"alias a0 = mat2x2f; {nested.Replace("alias a254 = array", "alias a254 = «array»")}", "Too many types are in each other here. There can be 255.");
        CheckProblems($"alias a0 = vec2f; {nested} struct «s» {{ a : i32, b : a254 }}", "Too many types are in each other here. There can be 255.");
        CheckProblems($"alias a0 = vec2f; {nested} const b = «array»(a254(), a254());", "Too many types are in each other here. There can be 255.");
    }

    private static void PartsExist()
    {
        const string header = "struct s { a : i32, b : vec3f } var<private> v : vec4f; var<private> t : s; @group(0) @binding(0) var image : texture_2d<f32>; var<private> m : mat2x2f; fn f(n : vec2i, i : i32, u : s) { let p = &v; ";
        (string Marked, string Message)[] samples =
        [
            ("t.«c»", "'s' has no 'c'."), ("u.«c»", "'s' has no 'c'."), ("frexp(1).«whole»", "'__frexp_result_abstract' has no 'whole'."), ("modf(1).«exp»", "'__modf_result_abstract' has no 'exp'."), ("i.«x»", "'i32' has no 'x'."), ("m.«x»", "'mat2x2<f32>' has no 'x'."), ("array(1).«length»", "'array<AbstractInt, 1>' has no 'length'."),
            ("n.«z»", "'vec2<i32>' has no 'z'. There are x, y, or else r, g, and up to four of them can be taken at once."), ("t.b.«w»", "'vec3<f32>' has no 'w'. There are x, y, z, or else r, g, b, and up to four of them can be taken at once."),
            ("v.«xg»", "'vec4<f32>' has no 'xg'. There are x, y, z, w, or else r, g, b, a, and up to four of them can be taken at once."), ("v.«xxxxx»", "'vec4<f32>' has no 'xxxxx'. There are x, y, z, w, or else r, g, b, a, and up to four of them can be taken at once."),
            ("v.xy.«z»", "'vec2<f32>' has no 'z'. There are x, y, or else r, g, and up to four of them can be taken at once."), ("p.«foo»", "'vec4<f32>' has no 'foo'. There are x, y, z, w, or else r, g, b, a, and up to four of them can be taken at once."),
            ("«i»[0]", "'i32' has no parts with numbers."), ("«t»[0]", "'s' has no parts with numbers."), ("«u»[0]", "'s' has no parts with numbers."), ("«image»[0]", "'texture_2d<f32>' has no parts with numbers."), ("v[«1.5»]", "An index has to be a whole number, and not 'AbstractFloat'."),
            ("v[«true»]", "An index has to be a whole number, and not 'bool'."), ("n[«n»]", "An index has to be a whole number, and not 'vec2<i32>'."),
            ("«*i»", "Only a pointer can be followed, and not 'i32'."), ("«*v»", "Only a pointer can be followed, and not 'vec4<f32>'."), ("«&i»", "There are only pointers to variables, and to parts of them. This is a value."), ("«&p»", "There are only pointers to variables, and to parts of them. This is a value."),
            ("«&n.x»", "There are only pointers to variables, and to parts of them. This is a value."), ("«&image»", "There are no pointers to textures and samplers."), ("«&v.x»", "There are no pointers to components of a vector."), ("«&v[0]»", "There are no pointers to components of a vector."),
            ("«&m[0][1]»", "There are no pointers to components of a vector."), ("«&v.xy»", "There are no pointers to components of a vector."), ("«&p.x»", "There are no pointers to components of a vector."), ("«&v.xy.x»", "There are no pointers to components of a vector."), ("«&v.xy[0]»", "There are no pointers to components of a vector."),
        ];
        foreach ((string marked, string message) in samples)
            CheckProblems($"{header} _ = {marked}; }}", message);
    }

    private static void StatementsChangeMemory()
    {
        const string header = "struct s { a : i32, b : vec3f, c : atomic<u32>, d : array<i32> } struct t { a : i32, b : vec3f } var<private> v : vec4f; var<private> w : t; @group(0) @binding(0) var<storage> r : t; @group(0) @binding(1) var<storage, read_write> q : s; "
            + "@group(0) @binding(2) var<uniform> u : t; @group(0) @binding(3) var image : texture_2d<f32>; fn f(n : vec2i, p : ptr<function, i32>, o : ptr<storage, t>) { var a = 1; var b = 1.5; let c = 1; ";
        string[] rightSamples =
        [
            "a = 2;", "a += 2;", "a++;", "a--;", "a = a * a;", "b = 1;", "b /= 2;", "v = vec4f();", "v.x = 1;", "v[a] = 1;", "v.xy = vec2(1);", "v.zx = v.xy;", "v.xy.y = 2;", "v.xyz *= 2;", "v.xxy.xz = v.xx;", "v *= mat4x4f();", "v.xy += v.zw;", "w.a++;", "w.b = vec3f();", "w.b.y -= 1;", "w = t();",
            "var d = 1u; d++; d--; d <<= d;", "*p = 1;", "*p += 1;", "(*p)++;", "q.a = 1;", "q.b.z = 1;", "q.d[1] = 2;", "q.d[1] <<= 2;", "a <<= 1;", "a |= 1;", "_ = n;", "_ = &q;", "_ = image;", "_ = p;", "_ = 1;", "_ = vec3();",
        ];
        foreach (string statement in rightSamples)
            CheckProblems($"{header} {statement} }}");

        const string isValue = "This is a value, and not a variable or a part of one. So nothing can be stored here.";
        (string Marked, string Message)[] samples =
        [
            ("«c» = 2;", isValue), ("«c»++;", isValue), ("«n» += vec2(1);", isValue), ("«n.x» = 1;", isValue), ("«n[0]» = 1;", isValue), ("«p» = p;", isValue), ("(«n») = n;", isValue),
            ("«r.a» = 1;", "This is in memory that cannot be changed. Its address space is 'storage', without 'read_write'."), ("«r.b.x» = 1;", "This is in memory that cannot be changed. Its address space is 'storage', without 'read_write'."), ("«r.a»++;", "This is in memory that cannot be changed. Its address space is 'storage', without 'read_write'."),
            ("«(*o).a» = 1;", "This is in memory that cannot be changed. Its address space is 'storage', without 'read_write'."), ("«u.a» = 1;", "This is in memory that cannot be changed. Its address space is 'uniform'."), ("«u.b[1]» += 1;", "This is in memory that cannot be changed. Its address space is 'uniform'."),
            ("«r.b.xy» = vec2f();", isValue), ("«image» = image;", "This is in memory that cannot be changed. Its address space is 'handle'."), ("«q.c» = 1;", "'atomic<u32>' is not constructible. So nothing can be stored here."), ("«q.c»++;", "'atomic<u32>' is not constructible. So nothing can be stored here."),
            ("«q.d» = q.d;", "'array<i32>' is not constructible. So nothing can be stored here."), ("«v.xx» = vec2f();", "A component cannot get two values."), ("«v.xyz.yxy» += vec3f();", "A component cannot get two values."), ("«v.xxy.xy» = vec2f();", "A component cannot get two values."),
            ("a = «1.5»;", "This has the type 'AbstractFloat', and it has to be 'i32'."), ("v.xy = «v»;", "This has the type 'vec4<f32>', and it has to be 'vec2<f32>'."), ("v.x = «a»;", "This has the type 'i32', and it has to be 'f32'."), ("«a += 1u»;", "'+' does not work with 'i32' and 'u32'."),
            ("«b <<= 1»;", "'<<' does not work with 'f32' and 'AbstractInt'."), ("«v.x *= v»;", "The result of this has the type 'vec4<f32>', and it has to be 'f32'."), ("«b»++;", "Only 'i32' and 'u32' can be counted up or down, and not 'f32'."), ("«v»--;", "Only 'i32' and 'u32' can be counted up or down, and not 'vec4<f32>'."),
            ("_ = «q.c»;", "There are no values of the type 'atomic<u32>'. But there can be a pointer to one."), ("_ = «q.d»;", "There are no values of the type 'array<i32>'. But there can be a pointer to one."), ("_ = «q»;", "There are no values of the type 's'. But there can be a pointer to one."),
        ];
        foreach ((string marked, string message) in samples)
            CheckProblems($"{header} {marked} }}", message);
    }

    private static void EveryStatementIsLookedAt()
    {
        // Wherever there is an X, a statement can be, and in each of these places it is a wrong one once.
        string[] places =
        [
            "X", "{ X }", "if true { X } else if true { X } else if true { X } else { X }", "switch 1 { case 1 { X } case 2, default { X } }", "switch 1 { default { X } }", "loop { X continuing { X break if true; } }", "loop { X continuing { X } }",
            "for (Y; true; Z) { X }", "while true { X }", "loop { if true { while true { X } } continuing { { X } } }",
        ];
        foreach (string place in places)
        {
            int count = place.Count(letter => letter is 'X' or 'Y' or 'Z');
            for (int wrong = 0; wrong < count; wrong++)
            {
                int index = 0;
                string marked = string.Concat(place.Select(letter => letter switch
                {
                    'X' => index++ == wrong ? "a = «1.5»;" : "a = 1;",
                    'Y' => index++ == wrong ? "var b : i32 = «1.5»" : "var b = 1",
                    'Z' => index++ == wrong ? "a = «1.5»" : "a++",
                    _ => $"{letter}",
                }));
                CheckProblems($"fn f() {{ var a = 1; {marked} }}", "This has the type 'AbstractFloat', and it has to be 'i32'.");
            }
        }

        // And so is each function of a module, whoever calls it.
        CheckProblems("fn f() { g(); } fn g() { h(); let a : i32 = «1.5»; } fn h() { let a : i32 = «1.5»; } fn i() { let a : i32 = «1.5»; }", [.. Enumerable.Repeat("This has the type 'AbstractFloat', and it has to be 'i32'.", 3)]);
    }

    private static void MemoryIsRead()
    {
        const string header = "struct s { a : i32, b : vec3f } var<private> v : vec4f; @group(0) @binding(0) var<storage> r : s; @group(0) @binding(1) var image : texture_2d<f32>; const c = array(1, 2); fn g(a : vec3f) { } "
            + "fn f(i : i32, u : ptr<uniform, vec4f>, w : ptr<private, vec4f>) { var a = 1; let p = &v; ";
        // What the part between « and » stands for, and what becomes of it there. A reference has an & in front.
        (string Marked, string Type, string Target)[] samples =
        [
            ("_ = «a»;", "&i32", "i32"), ("_ = «a» + 1;", "&i32", "i32"), ("_ = -«a»;", "&i32", "i32"), ("let b = «v»;", "&vec4<f32>", "vec4<f32>"), ("g(«v.xyz»);", "&vec3<f32>", "vec3<f32>"), ("_ = abs(«v.x»);", "&f32", "f32"), ("_ = vec2f(«v.x», 1);", "&f32", "f32"),
            ("v.x = «v.y»;", "&f32", "f32"), ("_ = v[«a»];", "&i32", "i32"), ("if «a» == 1 { }", "&i32", "i32"), ("_ = textureLoad(«image», vec2i(), 0);", "&texture_2d<f32>", "texture_2d<f32>"), ("let b = «image»;", "&texture_2d<f32>", "texture_2d<f32>"), ("_ = array(«a», 1);", "&i32", "i32"),
            ("switch «a» { default { } }", "&i32", "i32"),
            // These need the place itself.
            ("_ = &«v»;", "&vec4<f32>", "&vec4<f32>"), ("_ = «v».x;", "&vec4<f32>", "&vec4<f32>"), ("_ = «v».xy;", "&vec4<f32>", "&vec4<f32>"), ("_ = «v.xy».yx;", "&vec2<f32>", "&vec2<f32>"), ("_ = «v»[1];", "&vec4<f32>", "&vec4<f32>"), ("_ = «r».b;", "&s", "&s"), ("_ = «p».x;", "ptr<private, vec4<f32>>", "ptr<private, vec4<f32>>"),
            ("_ = «w».xy;", "ptr<private, vec4<f32>>", "ptr<private, vec4<f32>>"), ("_ = *«p»;", "ptr<private, vec4<f32>>", "ptr<private, vec4<f32>>"),
            // Several components of a vector that nobody can change are a value, so the whole vector is read for them.
            ("_ = «r.b».xy;", "&vec3<f32>", "vec3<f32>"), ("_ = «u».xy;", "ptr<uniform, vec4<f32>>", "vec4<f32>"), ("_ = «r.b».x;", "&vec3<f32>", "&vec3<f32>"),
            // Numbers get a type of their own as soon as nobody knows which of them it is.
            ("_ = «c»[1];", "array<AbstractInt, 2>", "array<AbstractInt, 2>"), ("_ = «c»[i];", "array<AbstractInt, 2>", "array<i32, 2>"), ("_ = «vec2(1, 2.5)»[i];", "vec2<AbstractFloat>", "vec2<f32>"),
        ];
        foreach ((string marked, string type, string target) in samples)
        {
            string source = $"{header}{new MarkedSource(marked).Text} }}";
            (Module module, IReadOnlyList<Problem> problems) = FindTypes(source);
            Check.Equal("", string.Join(" ", problems), $"What is wrong with {marked}");
            int start = header.Length + marked.IndexOf('«'), end = header.Length + marked.IndexOf('»') - 1;
            Expression part = WgslParserTests.FindParts(module.Declarations).OfType<Expression>().Single(part => part.Start == start && part.End == end);
            Check.Equal(type, Show(part.Type), $"What this stands for: {marked}");
            Check.Equal(target, Show(part.TargetType), $"What becomes of this: {marked}");
        }

        // Each component has a number, which counts from the beginning of the whole vector.
        foreach ((string components, string numbers) in new[] { ("xy", "0 1"), ("wzyx", "3 2 1 0"), ("bgr", "2 1 0"), ("zw.yx", "3 2"), ("wzyx.zwx.yz", "0 3") })
        {
            (Module module, _) = FindTypes($"{header} _ = v.{components}; }}");
            var view = (SwizzleType)((AssignmentStatement)((FunctionDeclaration)module.Declarations[^1]).Body.Statements[^1]).Value.Type!;
            Check.Equal(numbers, string.Join(" ", view.Components), $"The numbers of the components in v.{components}");
            Check.Equal("vec4<f32>", $"{view.Vector}", $"The vector that v.{components} is a part of");
        }
    }

    private static string Show(WgslType? type) => $"{(type is ReferenceType or SwizzleType ? "&" : "")}{type}";

    private static void UnknownNamesAreLeftAlone()
    {
        string[] sources =
        [
            "var<foo> a : i32;", "var<storage, foo> a : i32;", "var<private> a : foo;", "var<private> a : vec2<foo> = vec2f();", "alias a = texture_storage_2d<foo, bar>;", "alias a = array<foo, bar>; const b : a = 1;", "alias a = ptr<foo, bar>;", "const a = foo; const b = a + true;",
            "const a = foo(1); const_assert a;", "const a = foo<i32>(1, true);", "fn f(a : foo) -> bar { return a + 1; } fn g() { _ = f(1); _ = f(1).x; }", "struct s { a : foo } fn f(a : s) { _ = a.b; }", "@group(foo) @binding(bar) var a : sampler;", "const a = bitcast<foo>(1);",
            "fn f() { foo = 1; foo++; foo.x = 1; *foo = 1; _ = &foo; foo[1] = 1; if foo { } switch foo { default { } } return; }", "const a = atomic<foo>();", "const a = vec2<foo>(1, 2, 3);", "const a = array(foo, 1, true);",
        ];
        foreach (string source in sources)
        {
            var list = new ProblemList();
            Module module = Parser.Read(source, (Extensions)~0, list)!;
            Declaration[] order = NameResolver.Resolve(source, module, list)!;
            int count = list.Problems.Count;
            Check.True(count > 0, $"Nobody knows some names in {source}");
            TypeChecker.Check(module, order, list);
            Check.Equal("", string.Join(" ", list.Problems.Skip(count)), $"What else is wrong with {source}");
        }
    }

    private static void MistakesMakeOneProblem()
    {
        string[] samples =
        [
            // Whatever uses something wrong is not wrong itself, as far as anybody knows.
            "alias a = vec2<«vec2f»>; var<private> b : a; fn f(c : a) -> a { var d : a = c; d.x = 1; return d * 2; }", "struct s { a : «sampler» } var<private> b : s; fn f() -> s { _ = b.a; _ = s(1); return b; }", "const a = «1 + true»; const b = a + 1; var<private> c : array<i32, a> = b;",
            "fn f() -> «atomic<u32>» { return 1; } fn g() { let a = f(); _ = a + 1; }", "fn f(a : «atomic<u32>») { _ = a; } fn g() { f(1); f(true); }", "var<private> a : «array<i32>»; fn f() { a[0] = 1; _ = a; _ = &a; }", "var<private> a : array<i32, «0»>; fn f() { a[0] = 1.5; }",
            "fn f() { let a : «array<i32>» = array(1, 2); _ = a; }", "fn f() { var a = «g»; a += 1; if a { } switch a { default { } } while a { } } fn g() { }", "fn f() { let a = «vec2(1, 2, 3)»; _ = abs(a); _ = a.z; _ = a[9]; _ = -a; _ = &a; _ = array(a, 1); }",
            "const a = «abs(true)»; const_assert a; @group(a) @binding(0) var b : sampler;", "var<private> a = 1; const b = «a + true»; var<private> c : array<i32, «a & true»>; const d : i32 = «a | true»; const_assert «a < true»;", "fn f(a : ptr<function, «sampler»>) { _ = *a; (*a) = 1; _ = a.x; }", "const a = bitcast<«i32<i32>»>(1); const b : bool = a;", "fn f() { let a = g(«true + 1»); } fn g(a : i32) -> i32 { return a; }",
        ];
        foreach (string marked in samples)
        {
            var source = new MarkedSource(marked);
            (_, IReadOnlyList<Problem> problems) = FindTypes(source.Text);
            source.CheckProblems(problems, [.. problems.Take(marked.Count(character => character == '«')).Select(problem => problem.Message)]);
        }

        // A name can have any length, and a message not.
        string name = new('a', 200);
        CheckProblems($"struct {name} {{ a : i32 }} const b : i32 = «{name}(1)»;", $"This has the type '{new string('a', 40)}…', and it has to be 'i32'.");
        CheckProblems($"override {name} = 1; var<workgroup> b : array<i32, {name}>; fn f() {{ «b» = b; }}", $"'array<i32, {new string('a', 40)}…>' is not constructible. So nothing can be stored here.");
    }

    private static void LongModulesAreChecked()
    {
        const int count = 50_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        (string Source, int Problems)[] sources =
        [
            (Write(count, i => $"const a{i} = {(i == 0 ? "1" : $"a{i - 1} + 1")};") + $"const b = array<i32, a{count - 1}>();", 0), ($"fn f(a : f32) {{ {Write(count, _ => "_ = clamp(a, 0, 1);")} }}", 0), ($"fn f() {{ {Write(count, _ => "_ = clamp(true, 0, 1);")} }}", ProblemList.Most),
            ($"const a = array({Write(count, i => $"{i},")});", 0), ($"struct s {{ {Write(count, i => $"a{i} : i32,")} }} fn f(a : s) {{ {Write(count, i => $"_ = a.a{i};")} }}", 0), ($"fn f(a : u32) {{ switch a {{ case {Write(count, i => $"{i},")} default {{ }} }} }}", 0),
            // Each structure has the one before twice, so there are very many ways down.
            (Write(count, i => i % 200 == 0 ? $"struct s{i} {{ a : i32 }}" : $"struct s{i} {{ a : s{i - 1}, b : s{i - 1} }}") + "var<private> a : s199; fn f() { _ = a; }", 0), ($"fn f() {{ {Write(200, _ => $"_ = vec2({Write(count / 1000, _ => "1,")});")} }}", ProblemList.Most),
        ];
        foreach ((string source, int problems) in sources)
            Check.Equal(problems, FindTypes(source).Problems.Count, $"How many problems there are with \"{source[..60]}…\"");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");

        // As deep as a module can be, in several ways. A thread with a small stack is enough.
        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
        string[] values = [$"a{Repeat(" + a", 511)}", $"{Repeat("-", 127)}a", $"{Repeat("abs(", 127)}a{Repeat(")", 127)}", $"{Repeat("array(", 126)}a{Repeat(")", 126)}", $"vec2(a){Repeat(".xy", 509)}.x", $"array<i32, {Repeat("(", 120)}1{Repeat(")", 120)}>()"];
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (string value in values)
                    CheckProblems($"fn f(a : i32) {{ {Repeat("switch a { default { let a = a; if true { ", 63)} _ = {value}; {Repeat("} } }", 63)} }}");
            }
            catch (Exception caught)
            {
                exception = caught;
            }
        }, maxStackSize: 512 << 10);
        thread.Start();
        thread.Join();
        Check.Equal(null, exception, "What went wrong with the deepest modules");
    }

    /// <summary>Checks whether there is something wrong with a module. If so, it has to be one thing.</summary>
    private static void Accept(string source, bool isRight)
    {
        (_, IReadOnlyList<Problem> problems) = FindTypes(TypeHeader + source);
        Check.True(isRight ? problems.Count == 0 : problems.Count > 0, $"This is {(isRight ? "right" : "wrong")}: {source} {string.Join(" ", problems)}");
    }
}
