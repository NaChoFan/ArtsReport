package main

import (
	"errors"
	"fmt"
	"os"

	artsreport "github.com/NaChoFan/ArtsReport/sdk/go"
)

func main() {
	if err := run(os.Args[1:]); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func run(args []string) (err error) {
	const usage = "用法：sales-go [pdf|html|preview|design|script|print]"
	action := "pdf"
	if len(args) > 1 {
		return errors.New(usage)
	}
	if len(args) == 1 {
		action = args[0]
	}

	engine, err := artsreport.Load(os.Getenv("ARTSREPORT_RUNTIME_DIR"))
	if err != nil {
		return err
	}
	if action == "script" {
		result, err := engine.ExecuteScript("return 6*7;")
		if err != nil {
			return err
		}
		fmt.Println(result)
		return nil
	}

	items, err := os.ReadFile("items.json")
	if err != nil {
		return err
	}
	report, err := engine.Create()
	if err != nil {
		return err
	}
	defer func() { err = errors.Join(err, report.Close()) }()
	if err := report.Load("hello.artsreport.json"); err != nil {
		return err
	}
	if err := report.RegisterData("Items", string(items)); err != nil {
		return err
	}
	if err := report.SetParameter("Caption", "销售清单 · Go"); err != nil {
		return err
	}

	switch action {
	case "pdf", "html":
		format := artsreport.PDF
		if action == "html" {
			format = artsreport.HTML
		}
		output := "sales-go." + action
		if err := report.Prepare(0); err != nil {
			return err
		}
		if err := report.ExportPrepared(output, format); err != nil {
			return err
		}
		fmt.Println(output)
		return nil
	case "preview":
		return report.ShowDialog(0, artsreport.Preview, 0)
	case "design":
		return report.ShowDialog(0, artsreport.Design, artsreport.DesignSample)
	case "print":
		return report.Print("", 1)
	default:
		return errors.New(usage)
	}
}
