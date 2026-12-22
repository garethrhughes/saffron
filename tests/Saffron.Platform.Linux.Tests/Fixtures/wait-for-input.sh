#!/bin/sh
# A program for the process tests, started through a link of any name: it does not look at the name it was started by.
# It says "ready" once it runs, then waits on its input.
echo ready
read -r _
