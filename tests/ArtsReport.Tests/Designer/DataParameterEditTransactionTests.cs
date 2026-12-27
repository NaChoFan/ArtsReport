using System.Data;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证查询参数的状态层编辑原子性及完整元数据撤销，防止失败编辑污染模板。</summary>
public sealed class DataParameterEditTransactionTests
{
    /// <summary>更新异常、非法方向或长度不能提交先前已修改的字段或产生撤销记录。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FailedParameterEditPreservesOriginalState(int failure)
    {
        DesignerState state = new();
        ReportDataParameter parameter = new() { Name = "Amount", Size = 10, Precision = 18, Scale = 2 };
        Assert.ThrowsAny<Exception>(() => state.UpdateDataParameter(parameter, draft =>
        {
            draft.Name = "Changed";
            draft.Precision = 1;
            if (failure == 0) draft.Size = -2;
            else if (failure == 1) draft.Direction = (ParameterDirection)999;
            else throw new InvalidOperationException("模拟编辑失败");
        }));
        Assert.Equal("Amount", parameter.Name);
        Assert.Equal(10, parameter.Size);
        Assert.Equal((byte)18, parameter.Precision);
        Assert.Equal((byte)2, parameter.Scale);
        Assert.False(state.CanUndo);
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>有效编辑作为一个完整事务提交，零小数位、空文本默认值与MAX长度在撤销重做后保持。</summary>
    [Fact]
    public async Task SuccessfulParameterEditRoundTripsUndoRedo()
    {
        DesignerState state = new();
        ReportDataSource source = new() { Name = "TransactionSource" };
        ReportDataParameter parameter = new() { Name = "Amount", Size = 10, Precision = 18, Scale = 2 };
        source.Parameters.Add(parameter);
        state.Report.DataSources.Add(source);
        state.UpdateDataParameter(parameter, draft =>
        {
            draft.Size = -1;
            draft.Scale = 0;
            draft.DefaultValue = string.Empty;
            draft.Direction = ParameterDirection.InputOutput;
        });
        Assert.True(state.HasUnsavedChanges);
        await state.UndoAsync();
        ReportDataParameter undone = Assert.Single(state.Report.DataSources.Single(item => item.Name == "TransactionSource").Parameters);
        Assert.Equal(10, undone.Size);
        Assert.Equal((byte)2, undone.Scale);
        Assert.Null(undone.DefaultValue);
        Assert.Equal(ParameterDirection.Input, undone.Direction);
        await state.RedoAsync();
        ReportDataParameter redone = Assert.Single(state.Report.DataSources.Single(item => item.Name == "TransactionSource").Parameters);
        Assert.Equal(-1, redone.Size);
        Assert.Equal((byte)18, redone.Precision);
        Assert.Equal((byte)0, redone.Scale);
        Assert.Equal(string.Empty, redone.DefaultValue);
        Assert.Equal(ParameterDirection.InputOutput, redone.Direction);
    }
}
