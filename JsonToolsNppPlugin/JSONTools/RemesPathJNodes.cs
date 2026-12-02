using JSON_Tools.Utils;
using Kbg.NppPluginNET;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// various JNode classes used exclusively in RemesPath

namespace JSON_Tools.JSON_Tools
{
    [System.Diagnostics.DebuggerDisplay("JSlicer({slicer})")]
    /// <summary>
    /// A holder for arrays of 1-3 nullable ints. This is a convenience class for parsing of Remespath queries.
    /// </summary>
    public class JSlicer : JNode
    {
        // has to be a separate property because arrays don't implement IComparable
        public int?[] slicer;

        public JSlicer(int?[] slicer) : base(null, Dtype.SLICE, 0)
        {
            this.slicer = slicer;
        }
    }

    /// <summary>
    /// A stand-in for an object that is a function of the user's input.
    /// This can take on any value, including a scalar (e.g., len(@) is CurJson of type Dtype.INT).
    /// The Function field must take any object or null as input and return an object of the type reflected
    /// in the CurJson's type field.
    /// So for example, a CurJson node standing in for len(@) would be initialized as follows:
    /// CurJson(Dtype.INT, obj => obj.Length)
    /// </summary>
    public class CurJson : JNode
    {
        public Func<JNode, JNode> function;
        public override bool CanOperate => true;

        public CurJson(Dtype type, Func<JNode, JNode> function) : base(null, type, 0)
        {
            this.function = function;
        }

        /// <summary>
        /// A CurJson node that simply stands in for the current json itself (represented by @)
        /// Its function is the identity function.
        /// </summary>
        public CurJson() : base(null, Dtype.UNKNOWN, 0)
        {
            function = Identity;
        }

        public override string ToString(bool sortKeys = true, string keyValueSep = ": ", string itemSep = ", ", int maxLength = int.MaxValue)
        {
            return $"CurJson(type = {type}, function = {function.Method.Name})";
        }

        /// <summary>x -> x</summary>
        public static JNode Identity(JNode obj)
        {
            return obj;
        }

        /// <inheritdoc/>
        public override JNode Operate(JNode inp)
        {
            return function(inp);
        }
    }

    /// <summary>
    /// A JNode that is produced by compilation of an assignment expression,
    /// e.g. "@[@ < 2] = @ + 3"<br></br>
    /// In this example above, the Mutator produced would have
    /// added 3 (in-place) to all the values less than 2 in an array or object.<br></br>
    /// selector: CurJson(function=(function that selects all direct children with numeric values less than 2)),<br></br>
    /// mutator: CurJson(function=(function that adds 3 to the value of a numeric JNode))<br></br>
    /// The type of a JMutator is always UNKNOWN, the value is always null, and the position is always 0.
    /// </summary>
    public class JMutator : JNode
    {
        /// <summary>
        /// One of the following:<br></br>
        /// 1. A constant value that is transformed by mutator<br></br>
        /// 2. a function that selects children to be mutated from the input JSON
        /// </summary>
        public JNode selector;

        /// <summary>
        /// One of the following:<br></br>
        /// 1. A constant value that all children of selector are turned into<br></br>
        /// 2. a function that mutates each child that was selected by selector
        /// </summary>
        public JNode mutator;

        public override bool CanOperate => true;
        public override bool IsMutator => true;

        public JMutator(JNode selector, JNode mutator) : base(null, Dtype.UNKNOWN, 0)
        {
            this.selector = selector;
            this.mutator = mutator;
        }

        public override string ToString(bool sortKeys = true, string keyValueSep = ": ", string itemSep = ", ", int maxLength = int.MaxValue)
        {
            return $"JMutator(selector = {selector.ToString()}, mutator = {mutator.ToString()})";
        }

        /// <summary>
        /// Performs an in-place mutation of inp by selecting children with selector and mutating each selected child with mutator.<br></br>
        /// Returns inp, the JNode that was passed in, after mutation.<br></br>
        /// Assignment expressions are vectorized,<br></br>
        /// so @ = @ * 2 will:<br></br>
        /// * change [1, 2, 3] to [2, 4, 6]<br></br>
        /// * change {"a": 1.5, "b": -4.6} to {"a": 3.0, "b": -9.2}<br></br>
        /// * change 2 to 4
        /// </summary>
        public override JNode Operate(JNode inp)
        {
            JNode selected = selector is CurJson cjsel
                ? cjsel.function(inp) // selector filters input
                : selector;   // selector is a constant JNode independent of input
            if (mutator is CurJson cjmut)
            {
                var func = cjmut.function;
                if (selected is JObject xobj_)
                {
                    foreach (JNode v in xobj_.children.Values)
                    {
                        v.MutateInto(func(v));
                    }
                }
                else if (selected is JArray xarr)
                {
                    foreach (JNode v in xarr.children)
                    {
                        v.MutateInto(func(v));
                    }
                }
                else // x is a scalar
                {
                    selected.MutateInto(func(selected));
                }
                return inp;
            }
            // mutator is an unchanging value, so just perform the same change x or all children of x
            if (selected is JObject xobj)
            {
                foreach (JNode v in xobj.children.Values)
                {
                    v.MutateInto(mutator);
                }
            }
            else if (selected is JArray xarr)
            {
                foreach (JNode v in xarr.children)
                {
                    v.MutateInto(mutator);
                }
            }
            else
            {
                selected.MutateInto(mutator);
            }
            return inp;
        }
    }

    /// <summary>
    /// Contains the necessary context to repeatedly execute a multi-statement RemesPath query,<br></br>
    /// possibly including variable assignments or multiple mutations.<br></br>
    /// The type is always UNKNOWN, the position is always 0, and the value is always null.
    /// </summary>
    public class JQueryContext : JNode
    {
        public int indexInStatements { get; private set; } = 0;
        /// <summary>
        /// Will the query mutate input?
        /// </summary>
        private bool mutatesInput = false;
        public override bool CanOperate => true;
        public override bool IsMutator => mutatesInput;
        private List<JNode> statements;
        /// <summary>
        /// variables not dependent on input are stored as JNodes here,<br></br>
        /// but any variables that depend on input as stored as CurJson
        /// </summary>
        private Dictionary<string, JNode> locals;
        /// <summary>
        /// variables <i>not dependent on input</i> are not found in here.<br></br>
        /// variables dependent on input are stored as the result of execution of the CurJson stored under the same name in locals.
        /// </summary>
        private Dictionary<string, JNode> cachedLocals;
        /// <summary>
        /// when a loop variable (declared with "for" instead of "var") is assigned, it is added to the stack.<br></br>
        /// when the loop is ended with "end for;", it is popped off the stack.
        /// </summary>
        private List<VarAssign> loopVariableAssignmentStack;
        private Dictionary<int, string> tokenIndicesOfVariableReferences;
        /// <summary>
        /// false if the context contains a nondeterministic function like rand or randint
        /// </summary>
        public bool isDeterministic = true;

        /// <summary>
        /// Written to by the print() function.<br></br>
        /// Every time this.Operate(x) is called:<br></br>
        /// - this is emptied<br></br>
        /// - if the print() function is called, it writes to this<br></br>
        /// - when the query is done executing, the contents of this are written to <see cref="PRINT_LOG_FNAME"/> (in the config directory for this plugin)
        /// </summary>
        public StringBuilder printFunctionSB;

        /// <summary>
        /// a callback that fires after executing the query if printFunctionSB is not empty
        /// </summary>
        public Action printCallback;

        /// <summary>
        /// <see cref="PRINT_LOG_FNAME"> is emptied the first time print() is called in a JsonTools session,
        /// to avoid accumulating data over many sessions
        /// </summary>
        public static bool hasPrintedThisSession = false;

        public const string PRINT_LOG_FNAME = "RemesPathPrintLog.txt";
        public static readonly string printLogFullFname = Path.Combine(Npp.notepad.GetConfigDirectory(), Main.PluginName, JQueryContext.PRINT_LOG_FNAME);

        public JQueryContext() : base(null, Dtype.UNKNOWN, 0)
        {
            statements = new List<JNode>();
            locals = new Dictionary<string, JNode>();
            cachedLocals = new Dictionary<string, JNode>();
            loopVariableAssignmentStack = new List<VarAssign>();
            tokenIndicesOfVariableReferences = new Dictionary<int, string>();
            printFunctionSB = new StringBuilder();
            printCallback = null;
        }

        /// <summary>
        /// Run all the statements, and return the result.
        /// </summary>
        public override JNode Operate(JNode inp)
        {
            ArgFunction.InitializeGlobals(mutatesInput);
            printFunctionSB.Clear();
            try
            {
                JNode lastStatement = EvaluateStatementsFromStartToEnd(inp, 0, statements.Count);
                return lastStatement;
            }
            catch
            {
                throw;
            }
            finally
            {
                Reset();
                LogPrintSB();
            }
        }

        /// <summary>
        /// a "simple query" is a query with one statement and no variable assignments.<br></br>
        /// This definition is useful because up until JsonTools 5.7 it was the only kind of query possible.<br></br>
        /// If true, you can keep the first statement and discard the context.
        /// </summary>
        public bool IsSimpleQuery
        {
            get
            {
                if (statements.Count > 1)
                    return false;
                JNode firstStatement = statements[0];
                return !(firstStatement is VarAssign);
            }
        }

        public string[] Varnames()
        {
            return locals.Keys.ToArray();
        }

        /// <summary>
        /// add a statement to the end of this.statements and do all the necessary operations after a statement was added, including:<br></br>
        /// 1. incrementing this.indexInStatements<br></br>
        /// 2. updating this.locals<br></br>
        /// 3. if the statement is a loop variable assignment, pushing it onto the loopVariableAssignmentStack<br></br>
        /// 4. if the statement is a loop end, updating the IndexOfLoopEnd for the popped variable assignment<br></br>
        /// 5. if the statement is a JMutator, updating this.mutatesInput to true
        /// </summary>
        /// <param name="statement"></param>
        /// <exception cref="InvalidOperationException"></exception>
        public void AddStatement(JNode statement)
        {
            statements.Add(statement);
            indexInStatements = statements.Count;
            if (statement is VarAssign va)
            {
                if (va.AssignmentType == VariableAssignmentType.LOOP)
                {
                    loopVariableAssignmentStack.Add(va);
                }
                locals[va.Name] = va.GetInitialValueOfVariable(true);
            }
            else if (statement is LoopEnd)
            {
                if (loopVariableAssignmentStack.Count == 0)
                {
                    throw new InvalidOperationException("No loop variable was assigned when a LoopEnd was created");
                }
                var lastAssignedLoopVar = loopVariableAssignmentStack.Pop();
                lastAssignedLoopVar.IndexOfLoopEnd = indexInStatements;
            }
            else if (statement is JMutator)
                mutatesInput = true;
        }

        /// <summary>
        /// gets the value of a variable declared in a previous statement in the query.
        /// </summary>
        /// <param name="varname"></param>
        /// <param name="val"></param>
        /// <returns></returns>
        /// <exception cref="RemesPathNameException">if varname is the name of a variable that is declared in a subsequent statment</exception>
        public bool TryGetValue(int tokenIndex, string varname, out JNode val)
        {
            val = null;
            if (!locals.TryGetValue(varname, out JNode locval))
                return false;
            if (locval is null) // placeholder for undeclared variables
            {
                int indexOfDeclaration = statements.FindIndex(x => x is VarAssign va && va.Name == varname);
                throw new RemesPathNameException(varname, indexInStatements, indexOfDeclaration);
            }
            if (locval is CurJson cj)
            {
                // the variable is a function of input, so use the cached result of evaluating it
                tokenIndicesOfVariableReferences[tokenIndex] = varname;
                Func<JNode, JNode> getCachedValueForVarname = x => cachedLocals[varname];
                val = new CurJson(cj.type, getCachedValueForVarname);
                return true;
            }
            val = locval;
            return true;
        }

        /// <summary>
        /// return true if and only if a variable is referenced at any index ii in tokens such that ii &gt;= startIndex and ii &lt; endIndex
        /// </summary>
        public bool AnyVariableReferencedInRange(int startIndex, int endIndex)
        {
            return tokenIndicesOfVariableReferences.Keys.Any(x => x >= startIndex && x < endIndex);
        }

        /// <summary>
        /// if this is a simple query (one statement that isn't a variable assignment)
        /// return the first statement.<br></br>
        /// otherwise, return this
        /// </summary>
        /// <returns></returns>
        public JNode GetQuery()
        {
            if (IsSimpleQuery)
            {
                JNode firstStatement = statements[0];
                if (firstStatement is CurJson cj)
                {
                    Func<JNode, JNode> fun = cj.function;
                    JNode outfunc(JNode x)
                    {
                        // need to reset globals before each evalutation
                        ArgFunction.InitializeGlobals(false);
                        return fun(x);
                    }
                    return new CurJson(cj.type, outfunc);
                }
                else if (firstStatement is JMutator jm && jm.selector is CurJson selector)
                {
                    Func<JNode, JNode> selectorFunc = selector.function;
                    JNode newSelector(JNode x)
                    {
                        ArgFunction.InitializeGlobals(true);
                        return selectorFunc(x);
                    }
                    jm.selector = new CurJson(selector.type, newSelector);
                    return jm;
                }
                return firstStatement;
            }
            // clear locals because it was necessary to use actual values while building for propagation
            Reset();
            return this;
        }

        /// <summary>
        /// called during the EvaluateStatementsFromStartToEnd loop.<br></br>
        /// NOT called when the VarAssign is first created.<br></br>
        /// 1. resets va.value to va.OriginalValue (if needed)<br></br>
        /// 2. adds va.value to locals<br></br>
        /// 3a. if va.value is a function of input:<br></br>
        ///     evaluates va.value on inp and caches the result in cachedLocals<br></br>
        /// 3b. else:<br></br>
        ///     returns va.value
        /// </summary>
        /// <param name="va"></param>
        /// <param name="inp"></param>
        /// <returns></returns>
        private JNode AssignVariable(VarAssign va, JNode inp)
        {
            JNode vaval = va.GetInitialValueOfVariable(false);
            string varname = va.Name;
            locals[varname] = null;
            // important: add varname to locals AFTER evaluating cj.function(inp) and setting locals[varname] to null
            // because this way we correctly deal with issues where a variable is referenced
            // in the expression that first assigns it. (e.g. "var a = a + 3")
            JNode cachedVal = null;
            if (vaval is CurJson cj)
            {
                cachedVal = cj.function(inp);
                cachedLocals[varname] = cachedVal;
            }
            locals[varname] = vaval;
            return cachedVal is null ? vaval : cachedVal;
        }

        /// <summary>
        /// Given a loop variable va that is either a constant array or a function of input that evaluates to an array<br></br>
        /// run through every statement between va's declaration and the end of the loop (an "end for" or the end of the query)<br></br>
        /// once for every value in va's value.<br></br>
        /// Thus if va's value is [1, 2] for some input,<br></br>
        /// and there are three statements between va's declaration and the end of the query,<br></br>
        /// those three statements are evaluated once for va = 1 and once for va = 2.<br></br>
        /// When this function is finished running, this.indexInStatements will equal va.IndexOfLoopEnd or this.statements.Count, whichever is less 
        /// </summary>
        /// <param name="va"></param>
        /// <param name="inp"></param>
        /// <returns></returns>
        /// <exception cref="RemesPathLoopVarNotAnArrayException">if va does not evaluate to an array</exception>
        private JNode EvaluateForLoop(VarAssign va, JNode inp)
        {
            if (!cachedLocals.TryGetValue(va.Name, out JNode toLoopOver))
                throw new RemesPathNameException(va.Name, indexInStatements, va.IndexOfDeclaration);
            if (!(toLoopOver is JArray arr))
            {
                throw new RemesPathLoopVarNotAnArrayException(va, toLoopOver.type);
            }
            int endOfLoop = va.IndexOfLoopEnd > statements.Count ? statements.Count : va.IndexOfLoopEnd;
            int startOfLoop = va.IndexOfDeclaration + 1;
            if (startOfLoop >= endOfLoop || arr.children.Count == 0)
            {
                // no loop body (or empty array)
                // just return toLoopOver and don't waste time looping over its values
                indexInStatements = endOfLoop;
                return toLoopOver;
            }
            foreach (JNode child in arr.children)
            {
                cachedLocals[va.Name] = child;
                EvaluateStatementsFromStartToEnd(inp, startOfLoop, endOfLoop);
            }
            return toLoopOver;
        }

        /// <summary>
        /// loop through statements from index start to end.<br></br>
        /// when this function returns, this.indexInStatements will be equal to end.
        /// </summary>
        /// <param name="inp"></param>
        /// <param name="start"></param>
        /// <param name="end"></param>
        /// <returns></returns>
        private JNode EvaluateStatementsFromStartToEnd(JNode inp, int start, int end)
        {
            JNode lastStatement = null;
            indexInStatements = start;
            while (indexInStatements < end)
            {
                JNode statement = statements[indexInStatements];
                if (statement is VarAssign va)
                {
                    lastStatement = AssignVariable(va, inp);
                    if (va.AssignmentType == VariableAssignmentType.LOOP)
                        EvaluateForLoop(va, inp);
                    else
                        indexInStatements++;
                }
                else if (statement is LoopEnd)
                    indexInStatements++;
                else
                {
                    lastStatement = statement.CanOperate ? statement.Operate(inp) : statement;
                    indexInStatements++;
                }
            }
            ArgFunction.regexSearchResultsShouldBeCached = true;
            return lastStatement;
        }

        /// <summary>
        /// set all locals to null as placeholder and clear cached values of CurJson variables.
        /// </summary>
        private void Reset()
        {
            foreach (string varname in Varnames())
                locals[varname] = null;
            cachedLocals.Clear();
        }

        private void LogPrintSB()
        {
            if (printFunctionSB.Length == 0)
                return;
            if (printCallback != null)
                printCallback();
            Npp.CreateConfigSubDirectoryIfNotExists();
            FileInfo logFileInfo = new FileInfo(printLogFullFname);
            if (!logFileInfo.Exists)
                logFileInfo.Create();
            try
            {
                using (var fp = new StreamWriter(printLogFullFname, hasPrintedThisSession, Encoding.UTF8))
                {
                    fp.Write(printFunctionSB.ToString());
                    fp.Flush();
                }
            }
            finally
            {
                hasPrintedThisSession = true;
            }
        }
    }

    public enum VariableAssignmentType
    {
        INVALID,
        NORMAL,
        LOOP,
    }

    /// <summary>
    /// represents a variable assignment in RemesPath.<br></br>
    /// The value field is the JNode associated with the Name field by a "(var|for) &lt;Name&gt; = &lt;value&gt;;" expression.<br></br>
    /// The AssignmentType field is true if and only if the variable was declared using "for" instead of "var".<br></br>
    /// The type is always UNKNOWN and the position is always 0.
    /// </summary>
    public class VarAssign : JNode
    {
        public string Name { get; private set; }
        public VariableAssignmentType AssignmentType { get; private set; }
        /// <summary>
        /// the 0-based index of the statement where this variable was declared
        /// </summary>
        public int IndexOfDeclaration { get; private set; }
        /// <summary>
        /// the 0-based index of the statement where this variable's loop ends.<br></br>
        /// default int.MaxValue, so that by default the loop goes until the last statement
        /// </summary>
        public int IndexOfLoopEnd = int.MaxValue;
        /// <summary>
        /// a copy of the value of the variable when it was originally declared.<br></br>
        /// this.value can be mutated, but OriginalValue stays constant.
        /// </summary>
        private JNode OriginalValue;
        /// <summary>
        /// true if:<br></br>
        /// * this is originally declared as a function of input<br></br>
        /// * this is mutated at some point<br></br>
        /// * this is originally declared as a constant, but then redefined as a function of input
        /// </summary>
        public bool IsFunctionOfInput;

        public VarAssign(string name, JNode json, int indexOfDeclaration = 0, VariableAssignmentType assignmentType = VariableAssignmentType.NORMAL, bool isFunctionOfInput = false) : base(json, Dtype.UNKNOWN, 0)
        {
            Name = name;
            if (assignmentType == VariableAssignmentType.INVALID)
                throw new ArgumentException($"assignment type {assignmentType} is not valid", "assignmentType");
            IndexOfDeclaration = indexOfDeclaration;
            AssignmentType = assignmentType;
            OriginalValue = json is CurJson ? json : json.Copy();
            IsFunctionOfInput = isFunctionOfInput;
        }

        /// <summary>
        /// if this.value is CurJson OR NOT this.IsFunctionOfInput, returns this and mutates no state<br></br>
        /// Otherwise, reset this.value to a copy of this.OriginalValue and returns a CurJson that returns the copy when called.
        /// </summary>
        /// <returns></returns>
        public JNode GetInitialValueOfVariable(bool isCompiling)
        {
            bool valueNeedsReset = !(value is CurJson) && IsFunctionOfInput;
            if (valueNeedsReset && !isCompiling) // if it's compiling, this was just initialized so its value doesn't need to be reset
                value = OriginalValue.Copy();
            JNode vaval = (JNode)value;
            if (valueNeedsReset)
                return new CurJson(vaval.type, x => vaval);
            return vaval;
        }

        public override string ToString()
        {
            return $"VarAssign(name =\"{Name}\", value={((JNode)value).ToString()}, indexOfDeclaration = {IndexOfDeclaration}, indexOfCompletion = {IndexOfLoopEnd}, assignmentType = {AssignmentType})";
        }
    }

    public class LoopEnd : JNode
    {
        public LoopEnd() : base() { }

        public override string ToString(bool sortKeys = true, string keyValueSep = ": ", string itemSep = ", ", int maxLength = int.MaxValue)
        {
            return "LoopEnd()";
        }
    }
}
