# ScriptBeam

ScriptBeam runs C# script text against a context object and returns a result of the type you choose. The compiled code of every script can always be unloaded, so memory does not grow with the number of scripts or of executions.

## How it works

A script is compiled to an assembly, loaded into a collectible load context, run, and unloaded.

## Install

ScriptBeam targets .NET 10 and will be published as the NuGet package `ScriptBeam`.

## Quick start

Create a `ScriptEngine`, pass it the script text and a context object, and await the result.
