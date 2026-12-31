// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.


namespace Pomme.CodeGen;

internal class Program
{
    static void Main(string[] args)
    {
        var generator = new GeneratorApp();
        generator.Run();
    }
}

/*
public interface IHelloWorld;

public class HelloWorld : IHelloWorld;

public static class Playground
{
    public static int Test(HelloWorld helloWorld) => helloWorld.ExtensionValue;
}

internal static class HelloWorldExtensions
{
    extension<THelloWorld>(THelloWorld source) where THelloWorld: IHelloWorld
    {
        public int ExtensionValue => 33;
    }
}
*/
