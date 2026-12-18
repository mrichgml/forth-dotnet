using Forth.Runtime;

namespace Forth.Tests
{
    /// <summary>.NET interop: calling members, values crossing the boundary, callbacks and errors.</summary>
    public class InteropTests
    {
        private const string Prelude = """
            USING System
            USING System.Text
            USING System.Collections.Generic
            USING Forth.Tests.Interop
            """;

        private static ForthTestHost Host(bool optimize = true)
        {
            var h = new ForthTestHost(optimize: optimize);
            h.Run(Prelude);
            return h;
        }

        [Fact]
        public void Plan_example_builds_a_string()
        {
            var h = Host();
            string output = h.Print("""
                StringBuilder.new/0
                dup $" Hello, " .Append/1 drop
                dup $" Forth"   .Append/1 drop
                .ToString/0 obj.
                """);
            Assert.Equal("Hello, Forth ", output);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Same_results_interpreted_and_compiled(bool optimize)
        {
            const string body = """
                3 9 Math.Max/2 .
                $" abc" .Length .
                $" hello" .ToUpper obj.
                Color.Blue .
                3 4 Point.new/2 .Sum/0 .
                2e Math.Sqrt/1 f.
                Counter.new/0 dup 5 .Value! .Value .
                Counter.Answer .
                Counter.Greeting obj.
                """;
            var h = Host(optimize);
            string interpreted = h.Print(body);
            h.Run(": compiled " + body + " ;");
            string compiled = h.Print("compiled");
            Assert.Equal("9 3 HELLO 2 7 1.4142135623731 5 42 hi ", interpreted);
            Assert.Equal(interpreted, compiled);
        }

        [Fact]
        public void Overloads_are_chosen_from_argument_types()
        {
            var h = Host();
            Assert.Equal("long string object double ", h.Print("""
                5 Counter.Describe/1 obj.
                $" x" Counter.Describe/1 obj.
                Counter.new/0 Counter.Describe/1 obj.
                1.5e Counter.Describe/1 obj.
                """));
            Assert.Equal("int ", h.Print("5 Counter.Describe(Int32) obj."));
        }

        [Fact]
        public void Overload_choice_follows_changing_types_in_a_loop()
        {
            var h = Host();
            h.Run(": show ( x -- ) Counter.Describe/1 obj. ;");
            Assert.Equal("long string long string ", h.Print("""1 show $" a" show 2 show $" b" show"""));
        }

        [Fact]
        public void Properties_fields_and_statics()
        {
            var h = Host();
            Assert.Equal("7 99 bye 1 ", h.Print("""
                Counter.new/0 dup 7 .Value! .Value .
                Counter.new/0 dup 99 .Field! .Field .
                $" bye" Counter.Greeting! Counter.Greeting obj.
                $" hi" Counter.Greeting!
                Counter.new/0 dup .Tick .Value .
                """));
        }

        [Fact]
        public void Typed_instance_members_bind_at_compile_time()
        {
            var h = Host();
            h.Run(": len ( str -- n ) String.Length ; : up ( str -- str ) String.ToUpper/0 ;");
            Assert.Equal("5 ABC ", h.Print("""$" hello" len . $" abc" up obj."""));
        }

        [Fact]
        public void Floats_cross_on_the_float_stack()
        {
            var h = Host();
            Assert.Equal("15. 2.5 ", h.Print("""
                Counter.new/0 dup 10 .Value! 1.5e .Scale/1 f.
                5e 2e Math.Max/2 fdrop 2.5e f.
                """));
        }

        [Fact]
        public void Bool_results_are_flags_and_null_is_zero()
        {
            var h = Host();
            Assert.Equal(new long[] { -1, 0, 0 }, h.Run("""$" abc" $" b" .Contains/1  $" abc" $" z" .Contains/1  0 String.IsNullOrEmpty/1 0= """));
        }

        [Fact]
        public void Execution_tokens_become_delegates()
        {
            var h = Host();
            h.Run(": add ( a b -- c ) + ;");
            Assert.Equal(new long[] { 12 }, h.Run("' add Func<Int32,Int32,Int32>.from 5 7 Counter.Sum/3"));
        }

        [Fact]
        public void Events_call_forth_words()
        {
            var h = Host();
            h.Run("variable ticks : on-tick ( sender args -- ) 2drop 1 ticks +! ;");
            h.Run("0 ticks ! Counter.new/0 constant c  c ' on-tick .Ticked+  c .Tick c .Tick");
            Assert.Equal(new long[] { 2 }, h.Run("ticks @"));
            h.Run("c ' on-tick .Ticked-  c .Tick  drop");
            Assert.Equal(new long[] { 2 }, h.Run("ticks @"));
        }

        [Fact]
        public void Dotnet_exceptions_become_throw_codes()
        {
            var h = Host();
            h.Run(": parse ( str -- n ) Int64.Parse/1 ;");
            Assert.Equal("-512 FormatException ", h.Print("""$" x" ' parse catch . drop EXCEPTION@ Object.GetType/0 Type.Name obj."""));
            Assert.Equal(ForthError.DotNetException, h.ErrorCode("""$" x" parse"""));
        }

        [Fact]
        public void Binding_errors_are_reported_when_compiling()
        {
            var h = Host();
            Assert.Equal(ForthError.InteropBinding, h.ErrorCode(": bad Math.NoSuchThing/1 ;"));
            Assert.Equal(ForthError.UndefinedWord, h.ErrorCode(": bad NoSuchType.Foo ;"));
            Assert.Equal(ForthError.InteropBinding, h.ErrorCode("1 2 Math.Max"));
        }

        [Fact]
        public void Strings_convert_both_ways()
        {
            var h = Host();
            Assert.Equal("forth FORTH 42 ", h.Print("""s" forth" >str dup obj. .ToUpper str> type space 42 $str obj."""));
        }

        [Fact]
        public void Generic_types_and_methods()
        {
            var h = Host();
            Assert.Equal("3 10 0 ", h.Print("""
                List<Int64>.new/0 dup 30 .Add/1 dup 10 .Add/1 dup 20 .Add/1
                dup .Sort/0 dup .Count . 0 .Item/1 .
                Array.Empty<Int64>/0 .Length .
                """));
        }

        [Fact]
        public void Unused_objects_are_reclaimed_and_live_ones_kept()
        {
            var h = Host();
            h.Run("""variable keep  $" keep me" keep !""");
            h.Run(": churn 20000 0 do i $str drop loop ; churn");
            Assert.True(h.VM.Objects.Count < 5000, $"{h.VM.Objects.Count} objects still referenced");
            Assert.Equal("keep me ", h.Print("keep @ obj."));
        }

        [Fact]
        public void Constants_keep_their_objects()
        {
            var h = Host();
            h.Run("""$" kept" constant k""");
            h.Run(": churn 5000 0 do i $str drop loop ; churn");
            h.VM.Objects.Collect();
            Assert.Equal("kept ", h.Print("k obj."));
        }

        [Fact]
        public void Freed_handles_are_detected()
        {
            var h = Host();
            h.Run("""$" temp" 1000000 xor constant hidden""");     // hide the handle from the collector
            h.VM.Objects.Collect();
            Assert.Equal(ForthError.NotAnObject, h.ErrorCode("hidden 1000000 xor obj."));
        }
    }
}

namespace Forth.Tests.Interop
{
    public enum Color { Red, Green, Blue }

    public struct Point(int x, int y)
    {
        public int X = x;
        public int Y = y;

        public readonly int Sum() => X + Y;
    }

    public class Counter
    {
        public const int Answer = 42;

        public static string Greeting = "hi";

        public long Field;

        public event EventHandler? Ticked;

        public int Value { get; set; }

        public static string Describe(long n) => "long";

        public static string Describe(int n) => "int";

        public static string Describe(string s) => "string";

        public static string Describe(double d) => "double";

        public static string Describe(object o) => "object";

        public static int Sum(Func<int, int, int> f, int a, int b) => f(a, b);

        public void Tick()
        {
            Value++;
            Ticked?.Invoke(this, EventArgs.Empty);
        }

        public double Scale(double f) => Value * f;
    }
}
