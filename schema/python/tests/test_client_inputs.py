import json
import runpy
from pathlib import Path

import pytest

path = Path(__file__).resolve().parents[2] / "fixtures" / "verify_client_inputs.py"
matches_input = runpy.run_path(str(path))["matches"]


@pytest.mark.parametrize("selected", [True, False])
@pytest.mark.parametrize(("flag", "number"), [(False, 0), (True, 1)])
def test_boolean_drift_in_nested_input(tmp_path, selected, flag, number):
    source = tmp_path / "test" / "session.jsonl"
    source.parent.mkdir()
    record = {"steps": [{"executed": flag, "count": 2}]}
    item = {"path": "test/session.jsonl", "line": 1}
    if selected:
        item["fields"] = {"/steps": record["steps"]}
    else:
        item["record"] = record

    def matches(value):
        actual = {"steps": [{"count": 2.0, "executed": value}]}
        if selected:
            actual["extra"] = "ignored"
        source.write_text(json.dumps(actual))
        return matches_input(tmp_path, item)

    assert matches(flag)
    assert not matches(number)
