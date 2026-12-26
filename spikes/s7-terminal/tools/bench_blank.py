"""The floor: a nearly empty terminal repainted by one character at a time."""
from term import *
ask("bench PS1='READY> '; clear;0")
print(VIEW, "blank", json.dumps(ask("bench for i in {1..150}; do printf x; sleep 0.016; done; clear;0")))
